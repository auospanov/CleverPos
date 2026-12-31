using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

/// <summary>
/// Writes and reads LogicPOS work-session movements, the same way the desktop does
/// (DocumentProcessingUtils.PersistFinanceDocumentWorkSession, WorkSessionProcessor):
/// every paid document → FINANCE_DOCUMENT, one per payment method; cash also → CASHDRAWER_IN / CASHDRAWER_OUT;
/// manual deposits / withdrawals → CASHDRAWER_IN / CASHDRAWER_OUT without a document.
/// </summary>
public static class ShiftLedger
{
    /// <summary>Kazakhstan: an OFD shift may not run longer than 24 hours.</summary>
    public static readonly TimeSpan MaxShiftLength = TimeSpan.FromHours(24);

    /// <summary>Description prefix of the correction written at close when counted cash differs from expected.</summary>
    public const string AdjustmentPrefix = "Расхождение при закрытии";

    // Standard LogicPOS Oids (databasedata.sql), used if a type is missing.
    private static readonly Dictionary<string, (Guid Oid, uint Code, string Name, bool Drawer)> StandardTypes = new()
    {
        [WebPosWorkSessionMovementType.CashDrawerOpen] = (new Guid("821a6edd-3c9c-4cbe-ad6b-d0fb667f2f8b"), 10, "Open Cash Drawer", true),
        [WebPosWorkSessionMovementType.CashDrawerClose] = (new Guid("3095b26c-edae-47fc-b909-d209d7875c5f"), 20, "End-of-Day Closing", true),
        [WebPosWorkSessionMovementType.CashDrawerIn] = (new Guid("2ef29ce6-314c-4f40-897f-e31802dbeef3"), 30, "Cash In", true),
        [WebPosWorkSessionMovementType.CashDrawerOut] = (new Guid("069564cb-074a-4c91-931e-554454b1ab7e"), 40, "Cash Out", true),
        [WebPosWorkSessionMovementType.FinanceDocument] = (new Guid("f97c55f4-7309-4845-93e6-b1d34f919fb1"), 60, "Financial Document", false)
    };

    public static WebPosWorkSessionPeriod? FindOpen(Session session, Guid terminalOid) =>
        session.Query<WebPosWorkSessionPeriod>()
            .Where(p => p.Terminal != null &&
                        p.Terminal.Oid == terminalOid &&
                        p.PeriodType == WebPosWorkSessionPeriod.TypeTerminal &&
                        p.SessionStatus == WebPosWorkSessionPeriod.StatusOpen &&
                        !p.Disabled)
            .OrderByDescending(p => p.DateStart)
            .FirstOrDefault();

    /// <summary>The open shift of the till, or an error the cashier can act on. Call inside the document's unit of work.</summary>
    public static WebPosWorkSessionPeriod RequireOpenShift(Session session, Guid terminalOid, DateTime now)
    {
        WebPosWorkSessionPeriod period = FindOpen(session, terminalOid)
                                         ?? throw new InvalidOperationException("Смена закрыта. Откройте смену.");
        if (now - period.DateStart > MaxShiftLength)
        {
            throw new InvalidOperationException("Смена открыта больше 24 часов. Закройте смену (Z-отчёт) и откройте новую.");
        }

        return period;
    }

    /// <summary>
    /// Books a paid document into the shift: positive amounts for a sale, negative for a refund.
    /// Touches the shift so a concurrent close fails with a locking error instead of missing the document.
    /// </summary>
    public static void RecordDocument(Session session, WebPosWorkSessionPeriod period, WebFinDocumentFinanceMaster doc, IReadOnlyList<PaymentPart> payments, bool isReturn, DateTime now, WebSysUserDetail? user)
    {
        string description = $"{doc.DocumentNumber} : {(isReturn ? "Возврат" : "Продажа")}";
        WebPosWorkSessionMovementType document = EnsureType(session, WebPosWorkSessionMovementType.FinanceDocument);
        uint ord = 1;
        foreach (PaymentPart part in payments)
        {
            decimal amount = isReturn ? -part.Amount : part.Amount;
            Add(session, period, document, amount, description, now, ord++, user, doc, part.Method);
            if (part.IsCash)
            {
                string drawer = isReturn ? WebPosWorkSessionMovementType.CashDrawerOut : WebPosWorkSessionMovementType.CashDrawerIn;
                Add(session, period, EnsureType(session, drawer), amount, description, now, ord++, user, doc, part.Method);
            }
        }

        period.UpdatedAt = now;
    }

    internal static WebPosWorkSessionMovement Add(
        Session session,
        WebPosWorkSessionPeriod period,
        WebPosWorkSessionMovementType type,
        decimal amount,
        string? description,
        DateTime now,
        uint ord,
        WebSysUserDetail? user,
        WebFinDocumentFinanceMaster? doc = null,
        WebFinConfigurationPaymentMethod? method = null)
    {
        return new WebPosWorkSessionMovement(session)
        {
            Oid = Guid.NewGuid(),
            Ord = ord,
            Date = now,
            CreatedAt = now,
            MovementAmount = amount,
            Description = description is { Length: > 255 } ? description[..255] : description,
            Terminal = period.Terminal,
            UserDetail = user,
            WorkSessionPeriod = period,
            WorkSessionMovementType = type,
            DocumentFinanceMaster = doc,
            DocumentFinanceType = doc?.DocumentType,
            PaymentMethod = method,
            Disabled = false
        };
    }

    internal static WebPosWorkSessionMovementType EnsureType(Session session, string token)
    {
        WebPosWorkSessionMovementType? type = session.Query<WebPosWorkSessionMovementType>().FirstOrDefault(t => t.Token == token);
        if (type != null)
        {
            return type;
        }

        (Guid oid, uint code, string name, bool drawer) = StandardTypes[token];
        return session.GetObjectByKey<WebPosWorkSessionMovementType>(oid) ?? new WebPosWorkSessionMovementType(session)
        {
            Oid = oid,
            Ord = code,
            Code = code,
            Token = token,
            Designation = name,
            CashDrawerMovement = drawer,
            Disabled = false
        };
    }

    /// <summary>Movements that count: not disabled, and not of an annulled document (same filter as the desktop view).</summary>
    internal static List<WebPosWorkSessionMovement> LoadMovements(Session session, Guid[] periodOids) =>
        session.Query<WebPosWorkSessionMovement>()
            .Where(m => m.WorkSessionPeriod != null && periodOids.Contains(m.WorkSessionPeriod.Oid) && !m.Disabled)
            .ToList()
            .Where(m => m.DocumentFinanceMaster == null || m.DocumentFinanceMaster.DocumentStatusStatus != "A")
            .OrderBy(m => m.Date)
            .ThenBy(m => m.Ord)
            .ToList();

    internal static string TokenOf(WebPosWorkSessionMovement m) => m.WorkSessionMovementType?.Token ?? string.Empty;

    internal static bool IsAdjustment(WebPosWorkSessionMovement m) =>
        m.DocumentFinanceMaster == null && (m.Description ?? string.Empty).StartsWith(AdjustmentPrefix, StringComparison.Ordinal);

    /// <summary>Cash that should be in the drawer: opening + every cash in/out (sales, refunds, deposits, withdrawals).</summary>
    internal static decimal ExpectedCash(IEnumerable<WebPosWorkSessionMovement> movements)
    {
        decimal sum = 0m;
        foreach (WebPosWorkSessionMovement m in movements)
        {
            string t = TokenOf(m);
            if (t == WebPosWorkSessionMovementType.CashDrawerOpen ||
                ((t == WebPosWorkSessionMovementType.CashDrawerIn || t == WebPosWorkSessionMovementType.CashDrawerOut) && !IsAdjustment(m)))
            {
                sum += m.MovementAmount;
            }
        }

        return sum;
    }
}
