using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface ISaleAppService
{
    IReadOnlyList<PosArticleItem> SearchArticles(string? query, int take = 80);
    IReadOnlyList<WarehouseListItem> ListWarehouses();
    IReadOnlyList<PaymentMethodItem> ListPaymentMethods();
    SaleResult CompleteSale(SaleRequest request);
}

public sealed class SaleAppService : ISaleAppService
{
    private readonly ScopedXpoSession _xpo;

    public SaleAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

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

        return q.OrderBy(a => a.Designation)
            .Take(take)
            .Select(a => new PosArticleItem(a.Oid, a.Code, a.Designation, a.BarCode ?? string.Empty, a.Price1))
            .ToList();
    }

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

    public SaleResult CompleteSale(SaleRequest request)
    {
        if (request.Lines == null || request.Lines.Count == 0)
        {
            return SaleResult.Fail("Cart is empty.");
        }

        Session session = _xpo.Session;
        try
        {
            WebFinWarehouse? warehouse = session.GetObjectByKey<WebFinWarehouse>(request.WarehouseOid);
            if (warehouse == null || warehouse.Disabled)
            {
                return SaleResult.Fail("Warehouse not found.");
            }

            WebFinConfigurationPaymentMethod? payMethod = ResolvePaymentMethod(session, request.PaymentToken);
            WebFinDocumentFinanceType? docType = session.Query<WebFinDocumentFinanceType>()
                .FirstOrDefault(t => t.Acronym == "FS" || t.Acronym == "FR" || t.Acronym == "FT");
            WebCfgConfigurationCurrency? currency = session.Query<WebCfgConfigurationCurrency>()
                .FirstOrDefault(c => !c.Disabled && (c.Acronym == "KZT" || c.Acronym == "EUR"));

            DateTime now = DateTime.Now;
            string docNumber = $"WEB-{now:yyyyMMdd-HHmmss}-{Random.Shared.Next(100, 999)}";

            decimal totalFinal = 0m;
            List<(WebFinArticle Article, decimal Qty, decimal Price, decimal LineTotal)> resolved = new();
            foreach (SaleLineRequest line in request.Lines)
            {
                if (line.Quantity <= 0)
                {
                    continue;
                }

                WebFinArticle? article = session.GetObjectByKey<WebFinArticle>(line.ArticleOid);
                if (article == null || article.Disabled)
                {
                    return SaleResult.Fail($"Article {line.ArticleOid} not found.");
                }

                decimal price = line.UnitPrice > 0 ? line.UnitPrice : article.Price1;
                decimal lineTotal = Math.Round(price * line.Quantity, 2, MidpointRounding.AwayFromZero);
                totalFinal += lineTotal;
                resolved.Add((article, line.Quantity, price, lineTotal));
            }

            if (resolved.Count == 0)
            {
                return SaleResult.Fail("No valid lines.");
            }

            WebFinDocumentFinanceMaster master = new(session)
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
                TotalNet = totalFinal,
                TotalTax = 0m,
                TotalGross = totalFinal,
                TotalFinal = totalFinal,
                Payed = true,
                PayedDate = now,
                Disabled = false,
                Notes = $"Web POS · {request.PaymentToken} · warehouse {warehouse.Code}"
            };

            uint ord = 1;
            List<SaleReceiptLine> receiptLines = new();
            foreach ((WebFinArticle article, decimal qty, decimal price, decimal lineTotal) in resolved)
            {
                WebFinDocumentFinanceDetail detail = new(session)
                {
                    Oid = Guid.NewGuid(),
                    CreatedAt = now,
                    Ord = ord++,
                    Code = article.Code,
                    Designation = article.Designation,
                    Quantity = qty,
                    Price = price,
                    Vat = 0m,
                    TotalNet = lineTotal,
                    TotalGross = lineTotal,
                    TotalFinal = lineTotal,
                    DocumentMaster = master,
                    Article = article,
                    Warehouse = warehouse.Oid.ToString(),
                    Disabled = false
                };
                _ = detail;

                WebFinArticleWarehouse? stock = session.Query<WebFinArticleWarehouse>()
                    .FirstOrDefault(s =>
                        !s.Disabled &&
                        s.Article != null &&
                        s.Warehouse != null &&
                        s.Article.Oid == article.Oid &&
                        s.Warehouse.Oid == warehouse.Oid);
                if (stock != null)
                {
                    stock.Quantity -= qty;
                }
                else
                {
                    stock = new WebFinArticleWarehouse(session)
                    {
                        Oid = Guid.NewGuid(),
                        Article = article,
                        Warehouse = warehouse,
                        Quantity = -qty,
                        Disabled = false
                    };
                    _ = stock;
                }

                article.Accounting -= qty;
                receiptLines.Add(new SaleReceiptLine(article.Code, article.Designation, qty, price, lineTotal));
            }

            session.Save(master);
            session.FlushChanges();

            string receiptText = BuildReceiptText(docNumber, now, warehouse.Designation, receiptLines, totalFinal, payMethod?.Designation ?? request.PaymentToken);
            return new SaleResult(true, "Sale completed.", master.Oid, docNumber, totalFinal, receiptText, null);
        }
        catch (Exception ex)
        {
            try
            {
                session.DropChanges();
            }
            catch
            {
                // ignore
            }

            return SaleResult.Fail(ex.Message);
        }
    }

    private static WebFinConfigurationPaymentMethod? ResolvePaymentMethod(Session session, string paymentToken)
    {
        string token = (paymentToken ?? "MONEY").Trim().ToUpperInvariant();
        string[] aliases = token switch
        {
            "CASH" or "MONEY" or "НАЛ" => new[] { "MONEY", "CASH", "NUMERARIO" },
            "CARD" or "DEBIT" or "CREDIT" or "КАРТА" => new[] { "CARD", "DEBIT", "CREDIT", "MB", "TPA" },
            _ => new[] { token }
        };

        foreach (string a in aliases)
        {
            WebFinConfigurationPaymentMethod? m = session.Query<WebFinConfigurationPaymentMethod>()
                .FirstOrDefault(p => !p.Disabled && p.Token.ToUpper() == a);
            if (m != null)
            {
                return m;
            }
        }

        return session.Query<WebFinConfigurationPaymentMethod>().FirstOrDefault(p => !p.Disabled);
    }

    private static string BuildReceiptText(
        string docNumber,
        DateTime when,
        string warehouse,
        IReadOnlyList<SaleReceiptLine> lines,
        decimal total,
        string payment)
    {
        System.Text.StringBuilder sb = new();
        sb.AppendLine("MarketPos");
        sb.AppendLine(warehouse);
        sb.AppendLine(when.ToString("yyyy-MM-dd HH:mm"));
        sb.AppendLine(docNumber);
        sb.AppendLine("----------------");
        foreach (SaleReceiptLine line in lines)
        {
            sb.AppendLine($"{line.Designation}");
            sb.AppendLine($"  {line.Quantity:0.###} x {line.Price:0.00} = {line.Total:0.00}");
        }

        sb.AppendLine("----------------");
        sb.AppendLine($"TOTAL {total:0.00}");
        sb.AppendLine(payment);
        sb.AppendLine();
        return sb.ToString();
    }
}

public sealed record PosArticleItem(Guid Oid, string Code, string Designation, string BarCode, decimal Price1);

public sealed record PaymentMethodItem(Guid Oid, string Token, string Designation);

public sealed class SaleLineRequest
{
    public Guid ArticleOid { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class SaleRequest
{
    public Guid WarehouseOid { get; set; }
    public string PaymentToken { get; set; } = "MONEY";
    public List<SaleLineRequest> Lines { get; set; } = new();
}

public sealed record SaleReceiptLine(string Code, string Designation, decimal Quantity, decimal Price, decimal Total);

public sealed record SaleResult(
    bool Ok,
    string Message,
    Guid? DocumentOid,
    string? DocumentNumber,
    decimal TotalFinal,
    string? ReceiptText,
    string? Error)
{
    public static SaleResult Fail(string message) => new(false, message, null, null, 0m, null, message);
}
