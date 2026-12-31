using DevExpress.Xpo;
using DevExpress.Xpo.DB.Exceptions;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

/// <summary>
/// Cashier shifts on LogicPOS work sessions: a Day period (shared by all tills) with one Terminal period per till.
/// Open → sales / returns / cash in-out → X report any time → close with counted cash (Z report).
/// </summary>
public interface IShiftAppService
{
    /// <summary>The till of a LocalAgent device; created on first use.</summary>
    PosTill EnsureDeviceTill(Guid deviceId, string deviceName);

    /// <summary>Shared till for a browser without an agent (cash only).</summary>
    PosTill EnsureBrowserTill();

    ShiftState GetState(Guid terminalOid);

    ShiftOpResult OpenShift(Guid terminalOid, decimal openingCash, string? note, PosActor actor);

    ShiftOpResult CashMovement(Guid terminalOid, decimal amount, bool deposit, string? note, PosActor actor);

    /// <summary>Closes the shift with the cash the cashier counted; the result carries the Z report.</summary>
    ShiftOpResult CloseShift(Guid terminalOid, decimal countedCash, string? note, PosActor actor);

    ShiftReport? BuildReport(Guid periodOid);

    IReadOnlyList<ShiftListItem> RecentShifts(Guid terminalOid, int take = 10);
}

public sealed class ShiftAppService : IShiftAppService
{
    private const int MaxSaveAttempts = 3;
    private const string WebHardwarePrefix = "WEB-";
    internal const string BrowserHardwareId = "WEB-BROWSER";
    private const decimal MaxCashAmount = 100_000_000m;

    private readonly ScopedXpoSession _xpo;
    private readonly BusinessClock _clock;
    private readonly ILogger<ShiftAppService> _logger;

    public ShiftAppService(ScopedXpoSession xpo, BusinessClock clock, ILogger<ShiftAppService> logger)
    {
        _xpo = xpo;
        _clock = clock;
        _logger = logger;
    }

    public PosTill EnsureDeviceTill(Guid deviceId, string deviceName) =>
        EnsureTill(DeviceHardwareId(deviceId), $"Веб-касса {deviceName}".Trim());

    /// <summary>HardwareId of the till that belongs to an agent (the column holds 30 characters).</summary>
    internal static string DeviceHardwareId(Guid deviceId) => WebHardwarePrefix + deviceId.ToString("N")[..24];

    public PosTill EnsureBrowserTill() => EnsureTill(BrowserHardwareId, "Веб-касса (браузер)");

    private PosTill EnsureTill(string hardwareId, string name)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using UnitOfWork uow = new(_xpo.Session.DataLayer);
                WebPosTerminal? till = uow.Query<WebPosTerminal>().FirstOrDefault(t => t.HardwareId == hardwareId);
                if (till != null)
                {
                    return new PosTill(till.Oid, till.Designation);
                }

                // Code and Designation are unique in pos_configurationplaceterminal.
                uint code = (uow.Query<WebPosTerminal>().OrderByDescending(t => t.Code).Select(t => (uint?)t.Code).FirstOrDefault() ?? 0) + 10;
                string designation = Truncate(name, 100);
                if (uow.Query<WebPosTerminal>().Any(t => t.Designation == designation))
                {
                    designation = Truncate($"{name} #{code}", 100);
                }

                till = new WebPosTerminal(uow)
                {
                    Oid = Guid.NewGuid(),
                    Ord = code,
                    Code = code,
                    Designation = designation,
                    HardwareId = hardwareId,
                    CreatedAt = _clock.Now,
                    Disabled = false
                };
                uow.CommitChanges();
                _logger.LogInformation("Created web till {Name} ({HardwareId})", designation, hardwareId);
                return new PosTill(till.Oid, till.Designation);
            }
            catch (Exception ex) when (attempt < MaxSaveAttempts && ex is LockingException or ConstraintViolationException)
            {
                // Another browser created it at the same moment: read it on the next pass.
            }
        }
    }

    public ShiftState GetState(Guid terminalOid)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        WebPosTerminal? till = uow.GetObjectByKey<WebPosTerminal>(terminalOid);
        WebPosWorkSessionPeriod? open = ShiftLedger.FindOpen(uow, terminalOid);
        if (open == null)
        {
            return new ShiftState(terminalOid, till?.Designation ?? "?", null, null, false, 0m);
        }

        decimal expected = ShiftLedger.ExpectedCash(ShiftLedger.LoadMovements(uow, new[] { open.Oid }));
        return new ShiftState(
            terminalOid,
            till?.Designation ?? "?",
            open.Oid,
            open.DateStart,
            _clock.Now - open.DateStart > ShiftLedger.MaxShiftLength,
            expected);
    }

    public ShiftOpResult OpenShift(Guid terminalOid, decimal openingCash, string? note, PosActor actor)
    {
        if (openingCash < 0 || openingCash > MaxCashAmount)
        {
            return ShiftOpResult.Fail("Неверная сумма в кассе.");
        }

        return Retry("open shift", () =>
        {
            using UnitOfWork uow = new(_xpo.Session.DataLayer);
            WebSysUserDetail user = PosOperatorGate.Require(uow, actor, PosPermissions.Shift);
            WebPosTerminal till = uow.GetObjectByKey<WebPosTerminal>(terminalOid)
                                  ?? throw new InvalidOperationException("Касса не найдена.");
            if (ShiftLedger.FindOpen(uow, terminalOid) != null)
            {
                throw new InvalidOperationException("Смена уже открыта.");
            }

            DateTime now = _clock.Now;
            WebPosWorkSessionPeriod day = uow.Query<WebPosWorkSessionPeriod>()
                                              .Where(p => p.PeriodType == WebPosWorkSessionPeriod.TypeDay &&
                                                          p.SessionStatus == WebPosWorkSessionPeriod.StatusOpen &&
                                                          !p.Disabled)
                                              .OrderByDescending(p => p.DateStart)
                                              .FirstOrDefault()
                                          ?? NewPeriod(uow, WebPosWorkSessionPeriod.TypeDay, till, null, $"Day - {now:yyyy-MM-dd HH:mm:ss}", now);

            WebPosWorkSessionPeriod shift = NewPeriod(
                uow,
                WebPosWorkSessionPeriod.TypeTerminal,
                till,
                day,
                $"Terminal - {now:yyyy-MM-dd HH:mm:ss} - {till.Designation}",
                now);

            ShiftLedger.Add(uow, shift, ShiftLedger.EnsureType(uow, WebPosWorkSessionMovementType.CashDrawerOpen),
                openingCash, NoteOr(note, "Открытие смены"), now, 1, user);

            // Two browsers opening the same till at once: the second commit fails on the terminal's lock field.
            till.UpdatedAt = now;
            uow.CommitChanges();
            return new ShiftOpResult(true, "Смена открыта.", shift.Oid, null);
        });
    }

    public ShiftOpResult CashMovement(Guid terminalOid, decimal amount, bool deposit, string? note, PosActor actor)
    {
        if (amount <= 0 || amount > MaxCashAmount)
        {
            return ShiftOpResult.Fail("Укажите сумму больше нуля.");
        }

        return Retry(deposit ? "cash in" : "cash out", () =>
        {
            using UnitOfWork uow = new(_xpo.Session.DataLayer);
            WebSysUserDetail user = PosOperatorGate.Require(uow, actor, PosPermissions.Shift);
            DateTime now = _clock.Now;
            WebPosWorkSessionPeriod shift = ShiftLedger.FindOpen(uow, terminalOid)
                                            ?? throw new InvalidOperationException("Смена закрыта. Откройте смену.");

            if (!deposit)
            {
                decimal inDrawer = ShiftLedger.ExpectedCash(ShiftLedger.LoadMovements(uow, new[] { shift.Oid }));
                if (amount > inDrawer)
                {
                    throw new InvalidOperationException($"В кассе только {inDrawer:0.00}, изъять {amount:0.00} нельзя.");
                }
            }

            string token = deposit ? WebPosWorkSessionMovementType.CashDrawerIn : WebPosWorkSessionMovementType.CashDrawerOut;
            ShiftLedger.Add(uow, shift, ShiftLedger.EnsureType(uow, token), deposit ? amount : -amount,
                NoteOr(note, deposit ? "Внесение" : "Изъятие"), now, 1, user);
            shift.UpdatedAt = now;
            uow.CommitChanges();
            return new ShiftOpResult(true, deposit ? "Внесение записано." : "Изъятие записано.", shift.Oid, null);
        });
    }

    public ShiftOpResult CloseShift(Guid terminalOid, decimal countedCash, string? note, PosActor actor)
    {
        if (countedCash < 0 || countedCash > MaxCashAmount)
        {
            return ShiftOpResult.Fail("Неверная сумма в кассе.");
        }

        ShiftOpResult result = Retry("close shift", () =>
        {
            using UnitOfWork uow = new(_xpo.Session.DataLayer);
            WebSysUserDetail user = PosOperatorGate.Require(uow, actor, PosPermissions.Shift);
            DateTime now = _clock.Now;
            WebPosWorkSessionPeriod shift = ShiftLedger.FindOpen(uow, terminalOid)
                                            ?? throw new InvalidOperationException("Смена уже закрыта.");

            List<WebPosWorkSessionMovement> movements = ShiftLedger.LoadMovements(uow, new[] { shift.Oid });
            decimal expected = ShiftLedger.ExpectedCash(movements);
            uint ord = 1;

            // Like the desktop: a difference is booked as cash in / out, then the drawer is closed with the counted amount.
            decimal diff = countedCash - expected;
            if (diff != 0)
            {
                string token = diff > 0 ? WebPosWorkSessionMovementType.CashDrawerIn : WebPosWorkSessionMovementType.CashDrawerOut;
                ShiftLedger.Add(uow, shift, ShiftLedger.EnsureType(uow, token), diff,
                    $"{ShiftLedger.AdjustmentPrefix}: {(diff > 0 ? "излишек" : "недостача")} {Math.Abs(diff):0.00}", now, ord++, user);
            }

            ShiftLedger.Add(uow, shift, ShiftLedger.EnsureType(uow, WebPosWorkSessionMovementType.CashDrawerClose),
                countedCash, NoteOr(note, "Закрытие смены"), now, ord, user);

            WriteTotals(uow, shift, movements, now);
            shift.SessionStatus = WebPosWorkSessionPeriod.StatusClose;
            shift.DateEnd = now;
            shift.UpdatedAt = now;

            CloseDayIfLastWebShift(uow, shift, now);

            // Fails with a locking error if a sale was booked into the shift meanwhile; Retry then recounts.
            uow.CommitChanges();
            return new ShiftOpResult(true, "Смена закрыта.", shift.Oid, null);
        });

        return result.Ok && result.PeriodOid is Guid pid
            ? result with { Report = BuildReport(pid) }
            : result;
    }

    public ShiftReport? BuildReport(Guid periodOid)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        WebPosWorkSessionPeriod? shift = uow.GetObjectByKey<WebPosWorkSessionPeriod>(periodOid);
        if (shift == null || shift.PeriodType != WebPosWorkSessionPeriod.TypeTerminal)
        {
            return null;
        }

        List<WebPosWorkSessionMovement> movements = ShiftLedger.LoadMovements(uow, new[] { shift.Oid });
        decimal opening = 0m, deposits = 0m, withdrawals = 0m;
        decimal? counted = null;
        string? openedBy = null, closedBy = null;
        int salesCount = 0, returnsCount = 0;
        decimal salesTotal = 0m, returnsTotal = 0m, discounts = 0m;
        Dictionary<string, (string Name, decimal Sales, decimal Returns)> byPayment = new();
        // A mixed payment is several movements of one receipt.
        HashSet<Guid> seenDocuments = new();

        foreach (WebPosWorkSessionMovement m in movements)
        {
            switch (ShiftLedger.TokenOf(m))
            {
                case WebPosWorkSessionMovementType.CashDrawerOpen:
                    opening += m.MovementAmount;
                    openedBy ??= m.UserDetail != null ? PosOperatorGate.DisplayName(m.UserDetail) : null;
                    break;
                case WebPosWorkSessionMovementType.CashDrawerClose:
                    counted = m.MovementAmount;
                    closedBy = m.UserDetail != null ? PosOperatorGate.DisplayName(m.UserDetail) : null;
                    break;
                case WebPosWorkSessionMovementType.CashDrawerIn when m.DocumentFinanceMaster == null && !ShiftLedger.IsAdjustment(m):
                    deposits += m.MovementAmount;
                    break;
                case WebPosWorkSessionMovementType.CashDrawerOut when m.DocumentFinanceMaster == null && !ShiftLedger.IsAdjustment(m):
                    withdrawals += -m.MovementAmount;
                    break;
                case WebPosWorkSessionMovementType.FinanceDocument:
                    string token = m.PaymentMethod?.Token ?? PaymentTokens.Money;
                    (string name, decimal s, decimal r) = byPayment.TryGetValue(token, out var acc)
                        ? acc
                        : (m.PaymentMethod?.Designation ?? "Наличные", 0m, 0m);
                    bool firstPart = m.DocumentFinanceMaster == null || seenDocuments.Add(m.DocumentFinanceMaster.Oid);
                    if (m.MovementAmount >= 0)
                    {
                        salesCount += firstPart ? 1 : 0;
                        salesTotal += m.MovementAmount;
                        discounts += firstPart ? m.DocumentFinanceMaster?.TotalDiscount ?? 0m : 0m;
                        s += m.MovementAmount;
                    }
                    else
                    {
                        returnsCount += firstPart ? 1 : 0;
                        returnsTotal += -m.MovementAmount;
                        r += -m.MovementAmount;
                    }

                    byPayment[token] = (name, s, r);
                    break;
            }
        }

        decimal expected = ShiftLedger.ExpectedCash(movements);
        bool closed = shift.SessionStatus == WebPosWorkSessionPeriod.StatusClose;
        return new ShiftReport(
            shift.Oid,
            shift.Terminal?.Designation ?? "?",
            ShiftNumber(uow, shift),
            shift.DateStart,
            shift.DateEnd,
            closed,
            opening,
            salesCount,
            salesTotal,
            returnsCount,
            returnsTotal,
            byPayment.Select(kv => new ShiftPaymentTotal(kv.Key, kv.Value.Name, kv.Value.Sales, kv.Value.Returns))
                .OrderByDescending(p => PaymentTokens.IsCash(p.Token))
                .ThenBy(p => p.Name)
                .ToList(),
            deposits,
            withdrawals,
            expected,
            closed ? counted : null,
            closed && counted is decimal c ? c - expected : null,
            openedBy,
            closed ? closedBy : null,
            discounts);
    }

    public IReadOnlyList<ShiftListItem> RecentShifts(Guid terminalOid, int take = 10)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        return uow.Query<WebPosWorkSessionPeriod>()
            .Where(p => p.Terminal != null && p.Terminal.Oid == terminalOid &&
                        p.PeriodType == WebPosWorkSessionPeriod.TypeTerminal && !p.Disabled)
            .OrderByDescending(p => p.DateStart)
            .Take(take)
            .ToList()
            .Select(p => new ShiftListItem(p.Oid, p.DateStart, p.DateEnd, p.SessionStatus == WebPosWorkSessionPeriod.StatusClose))
            .ToList();
    }

    /// <summary>Running number of the shift on this till (1-based), for the report header.</summary>
    private static int ShiftNumber(Session session, WebPosWorkSessionPeriod shift)
    {
        Guid tid = shift.Terminal?.Oid ?? Guid.Empty;
        DateTime start = shift.DateStart;
        return session.Query<WebPosWorkSessionPeriod>()
            .Count(p => p.Terminal != null && p.Terminal.Oid == tid &&
                        p.PeriodType == WebPosWorkSessionPeriod.TypeTerminal && !p.Disabled &&
                        p.DateStart <= start);
    }

    /// <summary>pos_worksessionperiodtotal: net amount per payment method, as the desktop stores at close.</summary>
    private static void WriteTotals(Session uow, WebPosWorkSessionPeriod period, IEnumerable<WebPosWorkSessionMovement> movements, DateTime now)
    {
        uint ord = 1;
        foreach (IGrouping<Guid, WebPosWorkSessionMovement> g in movements
                     .Where(m => ShiftLedger.TokenOf(m) == WebPosWorkSessionMovementType.FinanceDocument && m.PaymentMethod != null)
                     .GroupBy(m => m.PaymentMethod!.Oid))
        {
            _ = new WebPosWorkSessionPeriodTotal(uow)
            {
                Oid = Guid.NewGuid(),
                Ord = ord++,
                PaymentMethod = g.First().PaymentMethod,
                Total = g.Sum(m => m.MovementAmount),
                Period = period,
                CreatedAt = now,
                Disabled = false
            };
        }
    }

    /// <summary>
    /// Closes the Day period when the web opened it and no other till still has a shift in it.
    /// A day opened by the desktop is left for the desktop to close.
    /// </summary>
    private static void CloseDayIfLastWebShift(Session uow, WebPosWorkSessionPeriod shift, DateTime now)
    {
        WebPosWorkSessionPeriod? day = shift.Parent;
        if (day == null || day.SessionStatus != WebPosWorkSessionPeriod.StatusOpen ||
            !(day.Terminal?.HardwareId ?? string.Empty).StartsWith(WebHardwarePrefix, StringComparison.Ordinal))
        {
            return;
        }

        Guid dayOid = day.Oid, shiftOid = shift.Oid;
        bool othersOpen = uow.Query<WebPosWorkSessionPeriod>()
            .Any(p => p.Parent != null && p.Parent.Oid == dayOid && p.Oid != shiftOid &&
                      p.SessionStatus == WebPosWorkSessionPeriod.StatusOpen && !p.Disabled);
        if (othersOpen)
        {
            return;
        }

        Guid[] children = uow.Query<WebPosWorkSessionPeriod>()
            .Where(p => p.Parent != null && p.Parent.Oid == dayOid)
            .Select(p => p.Oid)
            .ToArray();
        WriteTotals(uow, day, ShiftLedger.LoadMovements(uow, children), now);
        day.SessionStatus = WebPosWorkSessionPeriod.StatusClose;
        day.DateEnd = now;
        day.UpdatedAt = now;
    }

    private static WebPosWorkSessionPeriod NewPeriod(Session uow, int type, WebPosTerminal till, WebPosWorkSessionPeriod? parent, string designation, DateTime now) =>
        new(uow)
        {
            Oid = Guid.NewGuid(),
            PeriodType = type,
            SessionStatus = WebPosWorkSessionPeriod.StatusOpen,
            // Unique in pos_worksessionperiod.
            Designation = Truncate(designation, 100),
            DateStart = now,
            Terminal = till,
            Parent = parent,
            CreatedAt = now,
            UpdatedAt = now,
            Disabled = false
        };

    private ShiftOpResult Retry(string operation, Func<ShiftOpResult> action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (LockingException) when (attempt < MaxSaveAttempts)
            {
                _logger.LogInformation("Shift changed concurrently, retrying {Operation} (attempt {Attempt})", operation, attempt + 1);
            }
            catch (InvalidOperationException ex)
            {
                return ShiftOpResult.Fail(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Shift operation {Operation} failed", operation);
                return ShiftOpResult.Fail(ex is LockingException
                    ? "Смену одновременно изменили на другой кассе, попробуйте ещё раз."
                    : ex.Message);
            }
        }
    }

    private static string NoteOr(string? note, string fallback) =>
        Truncate(string.IsNullOrWhiteSpace(note) ? fallback : note.Trim(), 255);

    private static string Truncate(string s, int max) => s.Length > max ? s[..max] : s;
}

public sealed record PosTill(Guid Oid, string Name);

public sealed record ShiftState(Guid TerminalOid, string TerminalName, Guid? PeriodOid, DateTime? OpenedAt, bool Expired, decimal ExpectedCash)
{
    public bool IsOpen => PeriodOid != null;
}

public sealed record ShiftOpResult(bool Ok, string Message, Guid? PeriodOid, ShiftReport? Report)
{
    public static ShiftOpResult Fail(string message) => new(false, message, null, null);
}

public sealed record ShiftPaymentTotal(string Token, string Name, decimal Sales, decimal Returns)
{
    public decimal Net => Sales - Returns;
}

/// <param name="Number">Running shift number on this till.</param>
/// <param name="CountedCash">Cash counted at close (Z report only).</param>
/// <param name="Difference">Counted minus expected: positive = surplus, negative = shortage.</param>
/// <param name="OpenedBy">Cashier who opened the shift; <paramref name="ClosedBy"/> who closed it.</param>
/// <param name="Discounts">Given on the sales of the shift; the sales total is already without them.</param>
public sealed record ShiftReport(
    Guid PeriodOid,
    string TerminalName,
    int Number,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    bool Closed,
    decimal OpeningCash,
    int SalesCount,
    decimal SalesTotal,
    int ReturnsCount,
    decimal ReturnsTotal,
    IReadOnlyList<ShiftPaymentTotal> ByPayment,
    decimal Deposits,
    decimal Withdrawals,
    decimal ExpectedCash,
    decimal? CountedCash,
    decimal? Difference,
    string? OpenedBy,
    string? ClosedBy,
    decimal Discounts = 0m)
{
    public decimal Net => SalesTotal - ReturnsTotal;
}

public sealed record ShiftListItem(Guid PeriodOid, DateTime OpenedAt, DateTime? ClosedAt, bool Closed);
