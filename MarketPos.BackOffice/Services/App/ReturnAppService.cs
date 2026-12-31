using System.Text.RegularExpressions;
using DevExpress.Xpo;
using DevExpress.Xpo.DB.Exceptions;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

/// <summary>
/// Sale returns as LogicPOS credit notes (type NC): <c>DocumentParent</c> points at the sale, every line
/// carries a <c>fin_documentfinancedetailreference</c> to it, stock goes back to the sale's warehouse.
/// Already-returned quantity = sum of non-annulled NC lines per article (same rule as LogicPOS desktop).
/// </summary>
public interface IReturnAppService
{
    IReadOnlyList<ReturnableSaleListItem> FindSales(string? query, int take = 30);

    ReturnableSale? GetSale(Guid saleOid);

    /// <summary>Validates quantities against what is still returnable and prices the return. Writes nothing.</summary>
    ReturnQuote PrepareReturn(ReturnRequest request);

    /// <summary>Saves the credit note and puts stock back, in one transaction.</summary>
    ReturnResult CompleteReturn(ReturnQuote quote, Guid terminalOid, PosActor actor);

    /// <summary>Annuls a credit note and takes the stock out again (the card refund did not go through).</summary>
    bool AnnulReturn(Guid returnOid, string reason, Guid? userOid = null);

    /// <summary>Appends a note (refund RRN, OFD number) to a document.</summary>
    void AppendNote(Guid documentOid, string note);
}

public sealed partial class ReturnAppService : IReturnAppService
{
    /// <summary>LogicPOS "Credit Slip" / Nota de Crédito document type.</summary>
    public static readonly Guid CreditNoteTypeOid = new("fa924162-beed-4f2f-938d-919deafb7d47");

    private static readonly string[] SaleAcronyms = { "FS", "FR", "FT" };
    private const int MaxSaveAttempts = 3;

    private readonly ScopedXpoSession _xpo;
    private readonly BusinessClock _clock;
    private readonly ILogger<ReturnAppService> _logger;

    public ReturnAppService(ScopedXpoSession xpo, BusinessClock clock, ILogger<ReturnAppService> logger)
    {
        _xpo = xpo;
        _clock = clock;
        _logger = logger;
    }

    public IReadOnlyList<ReturnableSaleListItem> FindSales(string? query, int take = 30)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        IQueryable<WebFinDocumentFinanceMaster> q = uow.Query<WebFinDocumentFinanceMaster>()
            .Where(d => !d.Disabled &&
                        d.DocumentStatusStatus != "A" &&
                        d.DocumentType != null &&
                        SaleAcronyms.Contains(d.DocumentType.Acronym));
        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(d => d.DocumentNumber.Contains(term));
        }

        List<WebFinDocumentFinanceMaster> sales = q.OrderByDescending(d => d.Date)
            .Take(Math.Clamp(take, 1, 200))
            .ToList();
        IReadOnlyDictionary<Guid, IReadOnlyList<PaymentPart>> payments = DocumentPayments.Of(uow, sales);
        return sales
            .Select(d => new ReturnableSaleListItem(d.Oid, d.DocumentNumber, d.Date, d.TotalFinal, DocumentPayments.Label(payments[d.Oid])))
            .ToList();
    }

    public ReturnableSale? GetSale(Guid saleOid)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        return LoadSale(uow, saleOid);
    }

    public ReturnQuote PrepareReturn(ReturnRequest request)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        ReturnableSale? sale = LoadSale(uow, request.SaleOid);
        if (sale == null)
        {
            return ReturnQuote.Fail("Продажа не найдена или аннулирована.");
        }

        string reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length == 0)
        {
            return ReturnQuote.Fail("Укажите причину возврата.");
        }

        List<ReturnQuoteLine> lines = new();
        foreach (IGrouping<Guid, ReturnLineRequest> group in (request.Lines ?? new()).GroupBy(l => l.ArticleOid))
        {
            decimal qty = group.Sum(l => l.Quantity);
            if (qty <= 0)
            {
                continue;
            }

            ReturnableLine? line = sale.Lines.FirstOrDefault(l => l.ArticleOid == group.Key);
            if (line == null)
            {
                return ReturnQuote.Fail("Товара нет в этом чеке.");
            }

            if (qty > line.RemainingQuantity)
            {
                return ReturnQuote.Fail(
                    $"«{line.Designation}»: можно вернуть не больше {line.RemainingQuantity:0.###} (продано {line.SoldQuantity:0.###}, уже возвращено {line.ReturnedQuantity:0.###}).");
            }

            lines.Add(new ReturnQuoteLine(line.ArticleOid, line.Code, line.Designation, qty, line.UnitPrice, line.TotalFor(qty)));
        }

        if (lines.Count == 0)
        {
            return ReturnQuote.Fail("Выберите товары и количество для возврата.");
        }

        decimal sum = lines.Sum(l => l.Total);
        if (sum <= 0 || sum > sale.RemainingTotal)
        {
            return ReturnQuote.Fail($"Сумма возврата {sum:0.00} больше остатка по чеку {sale.RemainingTotal:0.00}.");
        }

        return new ReturnQuote(true, "ok", sale, reason.Length > 50 ? reason[..50] : reason, lines, sum, sale.CardPartOf(sum));
    }

    public ReturnResult CompleteReturn(ReturnQuote quote, Guid terminalOid, PosActor actor)
    {
        if (!quote.Ok || quote.Sale == null || quote.Lines.Count == 0)
        {
            return ReturnResult.Fail("Invalid return.");
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return SaveOnce(quote, terminalOid, actor);
            }
            catch (LockingException) when (attempt < MaxSaveAttempts)
            {
                _logger.LogInformation("Sale or stock changed concurrently, retrying return (attempt {Attempt})", attempt + 1);
            }
            catch (InvalidOperationException ex)
            {
                return ReturnResult.Fail(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Return save failed");
                return ReturnResult.Fail(ex is LockingException
                    ? "Чек или остатки изменились на другой кассе, попробуйте ещё раз."
                    : ex.Message);
            }
        }
    }

    public bool AnnulReturn(Guid returnOid, string reason, Guid? userOid = null)
    {
        for (int attempt = 1; attempt <= MaxSaveAttempts; attempt++)
        {
            try
            {
                using UnitOfWork uow = new(_xpo.Session.DataLayer);
                WebFinDocumentFinanceMaster? nc = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(returnOid);
                if (nc == null)
                {
                    return false;
                }

                if (nc.DocumentStatusStatus == "A")
                {
                    return true;
                }

                DateTime now = _clock.Now;
                nc.DocumentStatusStatus = "A";
                nc.DocumentStatusReason = Truncate(reason, 50);
                if (userOid is Guid uid && uow.GetObjectByKey<WebSysUserDetail>(uid) is WebSysUserDetail annulledBy)
                {
                    nc.DocumentStatusUser = SaleAppService.Code30(annulledBy.CodeInternal);
                }

                nc.DocumentStatusDate = now.ToString("yyyy-MM-ddTHH:mm:ss");
                nc.UpdatedAt = now;
                nc.Notes = AppendLine(nc.Notes, "Аннулирован: " + reason);

                foreach (WebFinDocumentFinanceDetail d in uow.Query<WebFinDocumentFinanceDetail>()
                             .Where(d => d.DocumentMaster != null && d.DocumentMaster.Oid == returnOid && d.Article != null)
                             .ToList())
                {
                    MoveStock(uow, d.Article!, ParseWarehouse(uow, d.Warehouse), -d.Quantity);
                }

                uow.CommitChanges();
                return true;
            }
            catch (LockingException) when (attempt < MaxSaveAttempts)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Annul of return {Oid} failed", returnOid);
                return false;
            }
        }

        return false;
    }

    public void AppendNote(Guid documentOid, string note)
    {
        try
        {
            using UnitOfWork uow = new(_xpo.Session.DataLayer);
            WebFinDocumentFinanceMaster? doc = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(documentOid);
            if (doc == null)
            {
                return;
            }

            doc.Notes = AppendLine(doc.Notes, note);
            uow.CommitChanges();
        }
        catch (Exception ex)
        {
            // Notes are informational; the document itself is already saved.
            _logger.LogWarning(ex, "Could not append note to document {Oid}", documentOid);
        }
    }

    private ReturnResult SaveOnce(ReturnQuote quote, Guid terminalOid, PosActor actor)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        DateTime now = _clock.Now;
        WebSysUserDetail cashier = PosOperatorGate.Require(uow, actor, PosPermissions.Return);
        WebPosWorkSessionPeriod shift = ShiftLedger.RequireOpenShift(uow, terminalOid, now);

        // Re-check inside the transaction: another till may have returned the same items meanwhile.
        ReturnableSale fresh = LoadSale(uow, quote.Sale!.SaleOid)
                               ?? throw new InvalidOperationException("Продажа не найдена или аннулирована.");
        foreach (ReturnQuoteLine line in quote.Lines)
        {
            ReturnableLine? sold = fresh.Lines.FirstOrDefault(l => l.ArticleOid == line.ArticleOid);
            if (sold == null || line.Quantity > sold.RemainingQuantity)
            {
                throw new InvalidOperationException($"«{line.Designation}» уже возвращён (другой кассой). Обновите чек.");
            }
        }

        if (fresh.CardPartOf(quote.Total) != quote.CardAmount)
        {
            throw new InvalidOperationException("По этому чеку только что был другой возврат, суммы на карту и наличными изменились. Обновите чек.");
        }

        WebFinDocumentFinanceMaster sale = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(fresh.SaleOid)!;
        IReadOnlyList<PaymentPart> paid = DocumentPayments.Of(uow, sale);
        PaymentPart[] refunds = new[]
            {
                new PaymentPart(paid.FirstOrDefault(p => p.IsCard)?.Method, quote.CardAmount),
                new PaymentPart((paid.FirstOrDefault(p => !p.IsCard) ?? paid[0]).Method, quote.CashAmount)
            }
            .Where(p => p.Amount > 0)
            .ToArray();
        WebFinDocumentFinanceType ncType = EnsureCreditNoteType(uow);
        WebFinWarehouse? warehouse = fresh.WarehouseOid is Guid wid ? uow.GetObjectByKey<WebFinWarehouse>(wid) : null;
        warehouse ??= uow.Query<WebFinWarehouse>().Where(w => !w.Disabled).OrderByDescending(w => w.IsDefault).FirstOrDefault();

        string number = $"WEB-NC-{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        WebFinDocumentFinanceMaster nc = new(uow)
        {
            Oid = Guid.NewGuid(),
            CreatedAt = now,
            Date = now,
            DocumentDate = now.ToString("yyyy-MM-dd"),
            SystemEntryDate = now.ToString("yyyy-MM-ddTHH:mm:ss"),
            DocumentNumber = number,
            DocumentStatusStatus = "N",
            DocumentType = ncType,
            DocumentParent = sale,
            PaymentMethod = refunds[^1].Method,
            Currency = sale.Currency,
            EntityName = sale.EntityName,
            EntityFiscalNumber = sale.EntityFiscalNumber,
            TotalNet = quote.Total,
            TotalTax = 0m,
            TotalGross = quote.Total,
            TotalFinal = quote.Total,
            Payed = true,
            PayedDate = now,
            Disabled = false,
            CreatedBy = cashier,
            CreatedWhere = shift.Terminal,
            DocumentCreatorUser = SaleAppService.Code30(cashier.CodeInternal),
            DocumentStatusUser = SaleAppService.Code30(cashier.CodeInternal),
            // LogicPOS shows the reason from Notes on credit notes.
            Notes = $"{quote.Reason} · возврат по {sale.DocumentNumber} · Web POS · " +
                    // A card return is annulled if the terminal refuses the refund, so it must not go to the OFD before that.
                    (quote.CardAmount > 0 ? FiscalMark.Held : FiscalMark.Pending)
        };

        uint ord = 1;
        foreach (ReturnQuoteLine line in quote.Lines)
        {
            WebFinArticle article = uow.GetObjectByKey<WebFinArticle>(line.ArticleOid)
                                    ?? throw new InvalidOperationException($"Товар {line.Code} не найден.");

            WebFinDocumentFinanceDetail detail = new(uow)
            {
                Oid = Guid.NewGuid(),
                CreatedAt = now,
                Ord = ord++,
                Code = article.Code,
                Designation = line.Designation,
                Quantity = line.Quantity,
                UnitMeasure = article.UnitMeasure?.Acronym,
                Price = line.UnitPrice,
                Vat = 0m,
                TotalNet = line.Total,
                TotalGross = line.Total,
                TotalFinal = line.Total,
                DocumentMaster = nc,
                Article = article,
                Warehouse = warehouse?.Oid.ToString(),
                Disabled = false
            };

            _ = new WebFinDocumentFinanceDetailReference(uow)
            {
                Oid = Guid.NewGuid(),
                CreatedAt = now,
                Ord = 0,
                DocumentMaster = sale,
                DocumentDetail = detail,
                Reference = sale.DocumentNumber,
                Reason = quote.Reason,
                Disabled = false
            };

            MoveStock(uow, article, warehouse, line.Quantity);
        }

        decimal cash = refunds.Where(p => p.IsCash).Sum(p => p.Amount);
        if (cash > 0)
        {
            decimal inDrawer = ShiftLedger.ExpectedCash(ShiftLedger.LoadMovements(uow, new[] { shift.Oid }));
            if (inDrawer < cash)
            {
                throw new InvalidOperationException($"В кассе {inDrawer:0.00} наличных — не хватает на возврат {cash:0.00}. Сделайте внесение.");
            }
        }

        ShiftLedger.RecordDocument(uow, shift, nc, refunds, isReturn: true, now, cashier);

        // Touch the sale so two tills returning the same receipt at once hit OptimisticLockField.
        sale.UpdatedAt = now;
        uow.CommitChanges();

        return new ReturnResult(true, "Возврат оформлен.", nc.Oid, number, now, quote.Total, null);
    }

    private static ReturnableSale? LoadSale(UnitOfWork uow, Guid saleOid)
    {
        WebFinDocumentFinanceMaster? sale = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(saleOid);
        if (sale == null || sale.Disabled || sale.DocumentStatusStatus == "A" ||
            sale.DocumentType == null || !SaleAcronyms.Contains(sale.DocumentType.Acronym))
        {
            return null;
        }

        List<WebFinDocumentFinanceDetail> soldDetails = uow.Query<WebFinDocumentFinanceDetail>()
            .Where(d => d.DocumentMaster != null && d.DocumentMaster.Oid == saleOid && !d.Disabled && d.Article != null)
            .ToList();

        // Non-annulled credit notes of this sale (web or desktop).
        List<WebFinDocumentFinanceDetail> returnedDetails = uow.Query<WebFinDocumentFinanceDetail>()
            .Where(d => d.DocumentMaster != null &&
                        d.DocumentMaster.DocumentParent != null &&
                        d.DocumentMaster.DocumentParent.Oid == saleOid &&
                        d.DocumentMaster.DocumentStatusStatus != "A" &&
                        !d.DocumentMaster.Disabled &&
                        d.DocumentMaster.DocumentType != null &&
                        d.DocumentMaster.DocumentType.Oid == CreditNoteTypeOid &&
                        !d.Disabled &&
                        d.Article != null)
            .ToList();

        Dictionary<Guid, (decimal Qty, decimal Total)> returned = returnedDetails
            .GroupBy(d => d.Article!.Oid)
            .ToDictionary(g => g.Key, g => (g.Sum(d => d.Quantity), g.Sum(d => d.TotalFinal)));

        List<ReturnableLine> lines = soldDetails
            .GroupBy(d => d.Article!.Oid)
            .Select(g =>
            {
                decimal qty = g.Sum(d => d.Quantity);
                decimal total = g.Sum(d => d.TotalFinal);
                (decimal rq, decimal rt) = returned.TryGetValue(g.Key, out var r) ? r : (0m, 0m);
                WebFinDocumentFinanceDetail first = g.OrderBy(d => d.Ord).First();
                // Unit price after discounts, from what the customer actually paid for the line.
                decimal unit = qty > 0 ? Math.Round(total / qty, 2, MidpointRounding.AwayFromZero) : first.Price;
                return new ReturnableLine(g.Key, first.Code, first.Designation, qty, total, unit, rq, rt);
            })
            .Where(l => l.SoldQuantity > 0)
            .OrderBy(l => l.Designation)
            .ToList();

        Guid? warehouseOid = soldDetails
            .Select(d => Guid.TryParse(d.Warehouse, out Guid w) ? w : (Guid?)null)
            .FirstOrDefault(w => w != null);

        IReadOnlyList<PaymentPart> paid = DocumentPayments.Of(uow, sale);
        decimal cardPaid = DocumentPayments.CardAmount(paid);
        decimal cardReturned = cardPaid == 0
            ? 0m
            : DocumentPayments.Of(uow, returnedDetails.Select(d => d.DocumentMaster!).Distinct().ToList())
                .Values.Sum(DocumentPayments.CardAmount);
        Match rrn = RrnRegex().Match(sale.Notes ?? string.Empty);

        return new ReturnableSale(
            sale.Oid,
            sale.DocumentNumber,
            sale.Date,
            sale.TotalFinal,
            sale.TotalFinal - returnedDetails.Sum(d => d.TotalFinal),
            DocumentPayments.Label(paid) is { Length: > 0 } label ? label : "Наличные",
            Math.Max(0m, cardPaid - cardReturned),
            rrn.Success ? rrn.Groups[1].Value : null,
            warehouseOid,
            lines);
    }

    private static WebFinDocumentFinanceType EnsureCreditNoteType(UnitOfWork uow)
    {
        WebFinDocumentFinanceType? nc = uow.GetObjectByKey<WebFinDocumentFinanceType>(CreditNoteTypeOid);
        if (nc != null)
        {
            return nc;
        }

        if (uow.Query<WebFinDocumentFinanceType>().Any(t => t.Acronym == "NC"))
        {
            // A credit-note type with another Oid would hide returns from LogicPOS desktop logic.
            throw new InvalidOperationException("В базе тип документа NC с нестандартным Oid — возвраты отключены, обратитесь в поддержку.");
        }

        // Web-provisioned databases may lack LogicPOS seed data: create the standard type.
        return new WebFinDocumentFinanceType(uow)
        {
            Oid = CreditNoteTypeOid,
            Acronym = "NC",
            Designation = "Credit Slip"
        };
    }

    private static void MoveStock(UnitOfWork uow, WebFinArticle article, WebFinWarehouse? warehouse, decimal delta)
    {
        if (warehouse != null)
        {
            WebFinArticleWarehouse? stock = uow.Query<WebFinArticleWarehouse>()
                .FirstOrDefault(s => !s.Disabled && s.Article != null && s.Warehouse != null &&
                                     s.Article.Oid == article.Oid && s.Warehouse.Oid == warehouse.Oid);
            if (stock != null)
            {
                stock.Quantity += delta;
            }
            else
            {
                _ = new WebFinArticleWarehouse(uow)
                {
                    Oid = Guid.NewGuid(),
                    Article = article,
                    Warehouse = warehouse,
                    Quantity = delta,
                    Disabled = false
                };
            }
        }

        article.Accounting += delta;
    }

    private static WebFinWarehouse? ParseWarehouse(UnitOfWork uow, string? value) =>
        Guid.TryParse(value, out Guid oid) ? uow.GetObjectByKey<WebFinWarehouse>(oid) : null;

    private static string AppendLine(string? notes, string line) =>
        string.IsNullOrWhiteSpace(notes) ? line : notes + " · " + line;

    private static string Truncate(string s, int max) => s.Length > max ? s[..max] : s;

    [GeneratedRegex(@"RRN\s+(\S+)")]
    private static partial Regex RrnRegex();
}

public sealed record ReturnableSaleListItem(Guid Oid, string DocumentNumber, DateTime Date, decimal Total, string Payment);

public sealed record ReturnableLine(
    Guid ArticleOid,
    string Code,
    string Designation,
    decimal SoldQuantity,
    decimal SoldTotal,
    decimal UnitPrice,
    decimal ReturnedQuantity,
    decimal ReturnedTotal)
{
    public decimal RemainingQuantity => Math.Max(0, SoldQuantity - ReturnedQuantity);

    /// <summary>
    /// Money for returning <paramref name="quantity"/> more. Counted from the paid sum, not from the rounded unit price:
    /// after a discount that price may be a fraction of a tiyn off, which adds up over many pieces.
    /// </summary>
    public decimal TotalFor(decimal quantity)
    {
        decimal left = Math.Max(0m, SoldTotal - ReturnedTotal);
        return quantity >= RemainingQuantity
            ? left
            : Math.Clamp(Math.Round(SoldTotal * (ReturnedQuantity + quantity) / SoldQuantity, 2, MidpointRounding.AwayFromZero) - ReturnedTotal, 0m, left);
    }
}

public sealed record ReturnableSale(
    Guid SaleOid,
    string DocumentNumber,
    DateTime Date,
    decimal Total,
    decimal RemainingTotal,
    string PaymentLabel,
    decimal CardLeft,
    string? Rrn,
    Guid? WarehouseOid,
    IReadOnlyList<ReturnableLine> Lines)
{
    /// <summary>
    /// How much of a return goes back to the card: the card first, up to what it paid, then cash —
    /// so card money never leaves the drawer as cash.
    /// </summary>
    public decimal CardPartOf(decimal amount) => Math.Min(amount, CardLeft);
}

public sealed class ReturnLineRequest
{
    public Guid ArticleOid { get; set; }
    public decimal Quantity { get; set; }
}

public sealed class ReturnRequest
{
    public Guid SaleOid { get; set; }
    public string? Reason { get; set; }
    public List<ReturnLineRequest> Lines { get; set; } = new();
}

public sealed record ReturnQuoteLine(Guid ArticleOid, string Code, string Designation, decimal Quantity, decimal UnitPrice, decimal Total);

public sealed record ReturnQuote(
    bool Ok,
    string Message,
    ReturnableSale? Sale,
    string Reason,
    IReadOnlyList<ReturnQuoteLine> Lines,
    decimal Total,
    decimal CardAmount = 0m)
{
    public decimal CashAmount => Total - CardAmount;

    public static ReturnQuote Fail(string message) =>
        new(false, message, null, string.Empty, Array.Empty<ReturnQuoteLine>(), 0m);
}

public sealed record ReturnResult(
    bool Ok,
    string Message,
    Guid? ReturnOid,
    string? DocumentNumber,
    DateTime Date,
    decimal Total,
    string? Error)
{
    public static ReturnResult Fail(string message) => new(false, message, null, null, default, 0m, message);
}
