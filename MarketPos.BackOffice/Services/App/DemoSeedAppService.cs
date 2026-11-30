using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface IDemoSeedAppService
{
    (bool Ok, string Message) EnsureDemoData();
}

/// <summary>
/// Minimal rows so /pos and /office work without thick-client first-run wizard.
/// </summary>
public sealed class DemoSeedAppService : IDemoSeedAppService
{
    private static readonly Guid WarehouseOid = Guid.Parse("aaaaaaaa-0001-0001-0001-000000000001");
    private static readonly Guid PayCashOid = Guid.Parse("aaaaaaaa-0002-0001-0001-000000000001");
    private static readonly Guid PayCardOid = Guid.Parse("aaaaaaaa-0002-0001-0001-000000000002");
    private static readonly Guid DocTypeFsOid = Guid.Parse("aaaaaaaa-0003-0001-0001-000000000001");
    private static readonly Guid CurrencyKztOid = Guid.Parse("aaaaaaaa-0004-0001-0001-000000000001");
    private static readonly Guid Article1Oid = Guid.Parse("aaaaaaaa-0005-0001-0001-000000000001");
    private static readonly Guid Article2Oid = Guid.Parse("aaaaaaaa-0005-0001-0001-000000000002");
    private static readonly Guid Article3Oid = Guid.Parse("aaaaaaaa-0005-0001-0001-000000000003");

    private readonly ScopedXpoSession _xpo;

    public DemoSeedAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public (bool Ok, string Message) EnsureDemoData()
    {
        try
        {
            Session session = _xpo.Session;
            int created = 0;

            WebFinWarehouse? wh = session.GetObjectByKey<WebFinWarehouse>(WarehouseOid)
                ?? session.Query<WebFinWarehouse>().FirstOrDefault(w => w.Code == "DEMO1");
            if (wh == null)
            {
                wh = new WebFinWarehouse(session)
                {
                    Oid = WarehouseOid,
                    Code = "DEMO1",
                    Designation = "Демо магазин",
                    IsDefault = true,
                    Disabled = false
                };
                created++;
            }
            else if (!wh.IsDefault)
            {
                wh.IsDefault = true;
            }

            if (session.GetObjectByKey<WebFinConfigurationPaymentMethod>(PayCashOid) == null &&
                !session.Query<WebFinConfigurationPaymentMethod>().Any(p => p.Token == "MONEY"))
            {
                _ = new WebFinConfigurationPaymentMethod(session)
                {
                    Oid = PayCashOid,
                    Token = "MONEY",
                    Designation = "Наличные",
                    Disabled = false
                };
                created++;
            }

            if (session.GetObjectByKey<WebFinConfigurationPaymentMethod>(PayCardOid) == null &&
                !session.Query<WebFinConfigurationPaymentMethod>().Any(p => p.Token == "CARD"))
            {
                _ = new WebFinConfigurationPaymentMethod(session)
                {
                    Oid = PayCardOid,
                    Token = "CARD",
                    Designation = "Карта",
                    Disabled = false
                };
                created++;
            }

            if (session.GetObjectByKey<WebFinDocumentFinanceType>(DocTypeFsOid) == null &&
                !session.Query<WebFinDocumentFinanceType>().Any(t => t.Acronym == "FS" || t.Acronym == "FR"))
            {
                _ = new WebFinDocumentFinanceType(session)
                {
                    Oid = DocTypeFsOid,
                    Acronym = "FS",
                    Designation = "Simplified Invoice"
                };
                created++;
            }

            if (session.GetObjectByKey<WebCfgConfigurationCurrency>(CurrencyKztOid) == null &&
                !session.Query<WebCfgConfigurationCurrency>().Any(c => c.Acronym == "KZT"))
            {
                _ = new WebCfgConfigurationCurrency(session)
                {
                    Oid = CurrencyKztOid,
                    Acronym = "KZT",
                    Disabled = false
                };
                created++;
            }

            created += EnsureArticle(session, Article1Oid, "1001", "Кофе американо", "4600001001", 700m, wh);
            created += EnsureArticle(session, Article2Oid, "1002", "Чай чёрный", "4600001002", 450m, wh);
            created += EnsureArticle(session, Article3Oid, "1003", "Вода 0.5л", "4600001003", 250m, wh);

            session.FlushChanges();
            int articles = session.Query<WebFinArticle>().Count(a => !a.Disabled);
            return (true, $"Demo ready. Created/updated ~{created} rows. Active articles: {articles}.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static int EnsureArticle(
        Session session,
        Guid oid,
        string code,
        string name,
        string barcode,
        decimal price,
        WebFinWarehouse warehouse)
    {
        WebFinArticle? article = session.GetObjectByKey<WebFinArticle>(oid)
            ?? session.Query<WebFinArticle>().FirstOrDefault(a => a.Code == code);
        int n = 0;
        if (article == null)
        {
            article = new WebFinArticle(session)
            {
                Oid = oid,
                Code = code,
                Designation = name,
                BarCode = barcode,
                Price1 = price,
                Accounting = 100m,
                Disabled = false
            };
            n++;
        }

        WebFinArticleWarehouse? stock = session.Query<WebFinArticleWarehouse>()
            .FirstOrDefault(s =>
                s.Article != null &&
                s.Warehouse != null &&
                s.Article.Oid == article.Oid &&
                s.Warehouse.Oid == warehouse.Oid);
        if (stock == null)
        {
            _ = new WebFinArticleWarehouse(session)
            {
                Oid = Guid.NewGuid(),
                Article = article,
                Warehouse = warehouse,
                Quantity = 100m,
                Disabled = false
            };
            n++;
        }
        else if (stock.Quantity < 10m)
        {
            stock.Quantity = 100m;
            n++;
        }

        return n;
    }
}
