using DevExpress.Xpo;
using DevExpress.Xpo.DB.Exceptions;
using MarketPos.BackOffice.Options;
using MarketPos.BackOffice.Xpo;
using Microsoft.Extensions.Options;

namespace MarketPos.BackOffice.Services.App;

public interface ISaleAppService
{
    IReadOnlyList<PosArticleItem> SearchArticles(string? query, int take = 80);

    /// <summary>Current name, price and unit of the given articles; those no longer on sale are left out.</summary>
    IReadOnlyList<PosArticleItem> GetArticles(IReadOnlyCollection<Guid> oids);

    IReadOnlyList<WarehouseListItem> ListWarehouses();
    IReadOnlyList<PaymentMethodItem> ListPaymentMethods();

    /// <summary>Percent off a line that needs no approval.</summary>
    decimal DiscountLimitPercent { get; }

    /// <summary>Validates the cart and prices it from the database. Writes nothing.</summary>
    SaleQuote PrepareSale(SaleRequest request);

    /// <summary>Saves the document and moves stock in one transaction, using the quoted prices.</summary>
    SaleResult CompleteSale(SaleQuote quote, string? paymentReference, Guid terminalOid, PosActor actor);
}

public sealed class SaleAppService : ISaleAppService
{
    private const int MaxSaveAttempts = 3;

    private readonly ScopedXpoSession _xpo;
    private readonly BusinessClock _clock;
    private readonly ILogger<SaleAppService> _logger;

    public SaleAppService(ScopedXpoSession xpo, BusinessClock clock, IOptions<BackOfficeOptions> options, ILogger<SaleAppService> logger)
    {
        DiscountLimitPercent = Math.Clamp(options.Value.CashierDiscountLimitPercent, 0m, 100m);
        _xpo = xpo;
        _clock = clock;
        _logger = logger;
    }

    public decimal DiscountLimitPercent { get; }

    public IReadOnlyList<PosArticleItem> SearchArticles(string? query, int take = 80)
    {
        IQueryable<WebFinArticle> q = _xpo.Session.Query<WebFinArticle>().Where(a => !a.Disabled);
        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(a =>
                a.Code.Contains(term) ||
                a.Designation.Contains(term) ||
                (a.BarCode != null && a.BarCode.Contains(term)));
        }

        return ToItems(q.OrderBy(a => a.Designation).Take(take));
    }

    public IReadOnlyList<PosArticleItem> GetArticles(IReadOnlyCollection<Guid> oids) =>
        oids.Count == 0
            ? Array.Empty<PosArticleItem>()
            : ToItems(_xpo.Session.Query<WebFinArticle>().Where(a => !a.Disabled && oids.Contains(a.Oid)));

    private static List<PosArticleItem> ToItems(IQueryable<WebFinArticle> q) =>
        q.Select(a => new { a.Oid, a.Code, a.Designation, a.BarCode, a.Price1, Unit = a.UnitMeasure!.Acronym, a.UseWeighingBalance })
            .ToList()
            .Select(a =>
            {
                PosUnit unit = PosUnit.From(a.Unit);
                return new PosArticleItem(a.Oid, a.Code, a.Designation, a.BarCode ?? string.Empty, a.Price1,
                    unit.Label, unit.Measured || a.UseWeighingBalance);
            })
            .ToList();

    public IReadOnlyList<WarehouseListItem> ListWarehouses()
    {
        return _xpo.Session.Query<WebFinWarehouse>()
            .Where(w => !w.Disabled)
            .OrderByDescending(w => w.IsDefault)
            .ThenBy(w => w.Code)
            .Select(w => new WarehouseListItem(w.Oid, w.Code, w.Designation, w.IsDefault))
            .ToList();
    }

    public IReadOnlyList<PaymentMethodItem> ListPaymentMethods()
    {
        return _xpo.Session.Query<WebFinConfigurationPaymentMethod>()
            .Where(p => !p.Disabled)
            .OrderBy(p => p.Designation)
            .Select(p => new PaymentMethodItem(p.Oid, p.Token, p.Designation))
            .ToList();
    }

    public SaleQuote PrepareSale(SaleRequest request)
    {
        if (request.Lines == null || request.Lines.Count == 0)
        {
            return SaleQuote.Fail("Cart is empty.");
        }

        // Fresh unit of work: the circuit-wide Session caches objects and would serve stale prices.
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        WebFinWarehouse? warehouse = uow.GetObjectByKey<WebFinWarehouse>(request.WarehouseOid);
        if (warehouse == null || warehouse.Disabled)
        {
            return SaleQuote.Fail("Warehouse not found.");
        }

        List<(WebFinArticle Article, PriceLine Line)> items = new();
        foreach (IGrouping<Guid, SaleLineRequest> group in request.Lines.GroupBy(l => l.ArticleOid))
        {
            decimal qty = group.Sum(l => l.Quantity);
            if (qty <= 0)
            {
                continue;
            }

            WebFinArticle? article = uow.GetObjectByKey<WebFinArticle>(group.Key);
            if (article == null || article.Disabled)
            {
                return SaleQuote.Fail($"Article {group.Key} not found.");
            }

            if (PosNumbers.CheckQuantity(qty) is string problem)
            {
                return SaleQuote.Fail($"«{article.Designation}»: {problem}");
            }

            // Price always comes from the database, never from the browser.
            decimal price = article.Price1;
            if (price < 0)
            {
                return SaleQuote.Fail($"Invalid price for {article.Code}.");
            }

            if (Math.Round(price * qty, 2, MidpointRounding.AwayFromZero) == 0 && price > 0)
            {
                return SaleQuote.Fail($"«{article.Designation}»: количество {qty:0.###} слишком мало, сумма получается 0.");
            }

            if (group.Count() > 1 && group.Any(l => l.Discount != null))
            {
                return SaleQuote.Fail($"«{article.Designation}»: товар со скидкой должен быть в чеке одной строкой.");
            }

            items.Add((article, new PriceLine(article.Designation, price, qty, group.First().Discount)));
        }

        if (items.Count == 0)
        {
            return SaleQuote.Fail("No valid lines.");
        }

        PricedReceipt priced = PosDiscounts.Price(items.Select(i => i.Line).ToList(), request.Discount);
        if (priced.Problem != null)
        {
            return SaleQuote.Fail(priced.Problem);
        }

        List<SaleQuoteLine> lines = items.Zip(priced.Lines, (i, p) => new SaleQuoteLine(
            i.Article.Oid, i.Article.Code, i.Article.Designation, i.Line.Quantity, i.Line.Price, p.Total, p.Discount, p.OwnPercent)).ToList();

        string token = string.IsNullOrWhiteSpace(request.PaymentToken) ? "MONEY" : request.PaymentToken.Trim().ToUpperInvariant();
        if (ResolvePaymentMethod(uow, token) == null)
        {
            return SaleQuote.Fail($"В базе нет способа оплаты «{(PaymentTokens.IsCard(token) ? "карта" : token)}» (fin_configurationpaymentmethod).");
        }

        return new SaleQuote(
            true,
            "ok",
            warehouse.Oid,
            warehouse.Code,
            warehouse.Designation,
            token,
            lines,
            priced.Total,
            ReceiptDiscountPercent: priced.ReceiptPercent);
    }

    public SaleResult CompleteSale(SaleQuote quote, string? paymentReference, Guid terminalOid, PosActor actor)
    {
        if (!quote.Ok || quote.Lines.Count == 0)
        {
            return SaleResult.Fail("Invalid quote.");
        }

        if (quote.Received is decimal received && (quote.IsCard || received < quote.Total))
        {
            return SaleResult.Fail("Полученная сумма не подходит к этой оплате.");
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return SaveOnce(quote, paymentReference, terminalOid, actor);
            }
            catch (LockingException) when (attempt < MaxSaveAttempts)
            {
                // Another till changed the same stock row — reload and retry with fresh values.
                _logger.LogInformation("Stock row changed concurrently, retrying sale (attempt {Attempt})", attempt + 1);
            }
            catch (InvalidOperationException ex)
            {
                return SaleResult.Fail(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Sale save failed");
                return SaleResult.Fail(ex is LockingException
                    ? "Остатки изменились на другой кассе, попробуйте ещё раз."
                    : ex.Message);
            }
        }
    }

    private SaleResult SaveOnce(SaleQuote quote, string? paymentReference, Guid terminalOid, PosActor actor)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        DateTime now = _clock.Now;
        bool aboveLimit = quote.Lines.Any(l => PosDiscounts.Exceeds(l.Gross, l.Discount, DiscountLimitPercent));
        WebSysUserDetail cashier = PosOperatorGate.Require(uow, actor, aboveLimit ? PosPermissions.Discount : null);
        WebSysUserDetail? approver = aboveLimit && actor.ApproverOid is Guid approverOid ? uow.GetObjectByKey<WebSysUserDetail>(approverOid) : null;
        WebPosWorkSessionPeriod shift = ShiftLedger.RequireOpenShift(uow, terminalOid, now);

        WebFinWarehouse warehouse = uow.GetObjectByKey<WebFinWarehouse>(quote.WarehouseOid)
                                    ?? throw new InvalidOperationException("Warehouse not found.");
        WebFinConfigurationPaymentMethod payMethod = ResolvePaymentMethod(uow, quote.PaymentToken)
                                                  ?? throw new InvalidOperationException("Payment method not found.");
        WebFinDocumentFinanceType? docType = uow.Query<WebFinDocumentFinanceType>()
            .FirstOrDefault(t => t.Acronym == "FS" || t.Acronym == "FR" || t.Acronym == "FT");
        WebCfgConfigurationCurrency? currency = uow.Query<WebCfgConfigurationCurrency>()
            .FirstOrDefault(c => !c.Disabled && (c.Acronym == "KZT" || c.Acronym == "EUR"));

        // Unique, sortable; NOT a LogicPOS fiscal series (no per-series numbering / hash chain yet).
        string docNumber = $"WEB-{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        WebFinDocumentFinanceMaster master = new(uow)
        {
            Oid = Guid.NewGuid(),
            CreatedAt = now,
            Date = now,
            DocumentDate = now.ToString("yyyy-MM-dd"),
            SystemEntryDate = now.ToString("yyyy-MM-ddTHH:mm:ss"),
            DocumentNumber = docNumber,
            DocumentStatusStatus = "N",
            DocumentType = docType,
            PaymentMethod = payMethod,
            Currency = currency,
            EntityName = "Final Consumer",
            EntityFiscalNumber = string.Empty,
            TotalNet = quote.Total,
            TotalTax = 0m,
            TotalGross = quote.Total + quote.Discount,
            TotalDiscount = quote.Discount,
            Discount = quote.ReceiptDiscountPercent,
            TotalFinal = quote.Total,
            TotalDelivery = quote.Received ?? quote.Total,
            TotalChange = quote.Change,
            Payed = true,
            PayedDate = now,
            CreatedBy = cashier,
            CreatedWhere = shift.Terminal,
            DocumentCreatorUser = Code30(cashier.CodeInternal),
            DocumentStatusUser = Code30(cashier.CodeInternal),
            Disabled = false,
            Notes = $"Web POS · {quote.PaymentToken}" +
                    (string.IsNullOrWhiteSpace(paymentReference) ? string.Empty : $" · RRN {paymentReference}") +
                    $" · warehouse {warehouse.Code}" +
                    (quote.Discount > 0 ? $" · скидка {quote.Discount:0.00}" : string.Empty) +
                    (approver != null ? $" · скидку подтвердил #{approver.Code}" : string.Empty) +
                    // In the sale's own transaction: a receipt cannot be saved and then forgotten.
                    $" · {FiscalMark.Pending}"
        };

        uint ord = 1;
        foreach (SaleQuoteLine line in quote.Lines)
        {
            WebFinArticle article = uow.GetObjectByKey<WebFinArticle>(line.ArticleOid)
                                    ?? throw new InvalidOperationException($"Article {line.Code} not found.");

            _ = new WebFinDocumentFinanceDetail(uow)
            {
                Oid = Guid.NewGuid(),
                CreatedAt = now,
                Ord = ord++,
                Code = article.Code,
                Designation = article.Designation,
                Quantity = line.Quantity,
                UnitMeasure = article.UnitMeasure?.Acronym,
                Price = line.Price,
                Vat = 0m,
                TotalNet = line.Total,
                Discount = line.DiscountPercent,
                TotalDiscount = line.Discount,
                TotalGross = line.Gross,
                TotalFinal = line.Total,
                DocumentMaster = master,
                Article = article,
                Warehouse = warehouse.Oid.ToString(),
                Disabled = false
            };

            WebFinArticleWarehouse? stock = uow.Query<WebFinArticleWarehouse>()
                .FirstOrDefault(s =>
                    !s.Disabled &&
                    s.Article != null &&
                    s.Warehouse != null &&
                    s.Article.Oid == article.Oid &&
                    s.Warehouse.Oid == warehouse.Oid);
            if (stock != null)
            {
                stock.Quantity -= line.Quantity;
            }
            else
            {
                _ = new WebFinArticleWarehouse(uow)
                {
                    Oid = Guid.NewGuid(),
                    Article = article,
                    Warehouse = warehouse,
                    Quantity = -line.Quantity,
                    Disabled = false
                };
            }

            article.Accounting -= line.Quantity;
        }

        ShiftLedger.RecordDocument(uow, shift, master, quote.Total, now, cashier);

        // UnitOfWork commits in one DB transaction; OptimisticLockField catches concurrent stock edits.
        uow.CommitChanges();

        return new SaleResult(true, "Sale completed.", master.Oid, docNumber, quote.Total, now, null);
    }

    internal static string? Code30(string? code) => code is { Length: > 30 } ? code[..30] : code;

    private static WebFinConfigurationPaymentMethod? ResolvePaymentMethod(Session session, string paymentToken)
    {
        string token = (paymentToken ?? "MONEY").Trim().ToUpperInvariant();
        string[] aliases = PaymentTokens.IsCard(token) ? PaymentTokens.CardAliases
            : PaymentTokens.IsCash(token) ? PaymentTokens.CashAliases
            : new[] { token };

        foreach (string a in aliases)
        {
            WebFinConfigurationPaymentMethod? m = session.Query<WebFinConfigurationPaymentMethod>()
                .FirstOrDefault(p => !p.Disabled && p.Token.ToUpper() == a);
            if (m != null)
            {
                return m;
            }
        }

        // No silent fallback: a card sale booked as cash would break the shift cash count.
        return null;
    }
}

/// <param name="Measured">Sold by weight or measure: ask for the quantity.</param>
public sealed record PosArticleItem(
    Guid Oid,
    string Code,
    string Designation,
    string BarCode,
    decimal Price1,
    string Unit,
    bool Measured);

public sealed record PaymentMethodItem(Guid Oid, string Token, string Designation);

public sealed class SaleLineRequest
{
    public Guid ArticleOid { get; set; }
    public decimal Quantity { get; set; }
    public SaleDiscount? Discount { get; set; }
}

public sealed class SaleRequest
{
    public Guid WarehouseOid { get; set; }
    public string PaymentToken { get; set; } = "MONEY";
    public List<SaleLineRequest> Lines { get; set; } = new();

    /// <summary>Off the whole receipt, after the line discounts.</summary>
    public SaleDiscount? Discount { get; set; }
}

/// <param name="Total">To pay, after every discount.</param>
/// <param name="Discount">Taken off, with the line's share of the receipt discount.</param>
/// <param name="DiscountPercent">The line's own discount only.</param>
public sealed record SaleQuoteLine(
    Guid ArticleOid,
    string Code,
    string Designation,
    decimal Quantity,
    decimal Price,
    decimal Total,
    decimal Discount = 0m,
    decimal DiscountPercent = 0m)
{
    public decimal Gross => Total + Discount;
}

public sealed record SaleQuote(
    bool Ok,
    string Message,
    Guid WarehouseOid,
    string WarehouseCode,
    string WarehouseName,
    string PaymentToken,
    IReadOnlyList<SaleQuoteLine> Lines,
    decimal Total,
    decimal? Received = null,
    decimal ReceiptDiscountPercent = 0m)
{
    public decimal Discount => Lines.Sum(l => l.Discount);

    public bool IsCard => PaymentTokens.IsCard(PaymentToken);

    public decimal Change => Received is decimal r ? r - Total : 0m;

    /// <summary>Cash handed over by the buyer; null = exactly the total.</summary>
    public SaleQuote WithReceived(decimal? received) =>
        !Ok || received == null ? this
        : CheckReceived(Total, received.Value) is string problem ? Fail(problem)
        : this with { Received = received };

    /// <summary>Returns the problem, or null.</summary>
    public static string? CheckReceived(decimal total, decimal received) =>
        received < total ? $"Получено меньше суммы чека: не хватает {total - received:0.00}."
        : received - total > PosNumbers.MaxChange ? "Слишком большая сумма — проверьте, что введено."
        : null;

    public static SaleQuote Fail(string message) =>
        new(false, message, Guid.Empty, string.Empty, string.Empty, string.Empty, Array.Empty<SaleQuoteLine>(), 0m);
}

public sealed record SaleResult(
    bool Ok,
    string Message,
    Guid? DocumentOid,
    string? DocumentNumber,
    decimal TotalFinal,
    DateTime Date,
    string? Error)
{
    public static SaleResult Fail(string message) => new(false, message, null, null, 0m, default, message);
}
