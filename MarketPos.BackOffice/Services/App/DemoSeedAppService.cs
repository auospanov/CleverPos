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
    private static readonly Guid Article4Oid = Guid.Parse("aaaaaaaa-0005-0001-0001-000000000004");

    private readonly ScopedXpoSession _xpo;

    public DemoSeedAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public (bool Ok, string Message) EnsureDemoData()
    {
        try
        {
            using UnitOfWork session = new(_xpo.Session.DataLayer);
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
            created += EnsureArticle(session, Article4Oid, "1004", "Сыр весовой", "4600001004", 4200m, wh, EnsureKilogram(session));
            bool demoCashier = EnsureDemoCashier(session);
            created += demoCashier ? 1 : 0;

            session.CommitChanges();
            int articles = session.Query<WebFinArticle>().Count(a => !a.Disabled);
            return (true, $"Demo ready. Created/updated ~{created} rows. Active articles: {articles}." +
                          (demoCashier ? $" Кассир «Демо кассир», PIN {DemoCashierPin}." : string.Empty));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private const string DemoCashierPin = "1111";
    private static readonly Guid DemoProfileOid = new("6d3f0c1e-2b7a-4f1e-9c55-0a1b2c3d4e01");
    private static readonly Guid DemoCashierOid = new("6d3f0c1e-2b7a-4f1e-9c55-0a1b2c3d4e02");

    // Permission items the web POS checks; the existing LogicPOS row is reused by Token, these Oids only fill a gap.
    private static readonly (string Token, Guid Oid, string Name)[] DemoPermissions =
    {
        (PosPermissions.Shift, new Guid("b55180d6-5992-4261-a6c9-cb8a43edd798"), "Work Sessions :: All Operations"),
        (PosPermissions.Return, new Guid("3146b0c6-94e4-4b70-9d88-24a7e656d69d"), "Financial Documents :: Cancel Document"),
        (PosPermissions.RemoveFromCart, new Guid("b55180d6-5992-4261-a6c9-cb8a43e28798"), "Ticket List :: Remove Items"),
        (PosPermissions.Discount, new Guid("b55180d6-5992-4261-2812-cb8a43e28728"), "Ticket List :: Update Price")
    };

    /// <summary>A cashier with all POS rights, only when the database has no user with a PIN yet.</summary>
    private static bool EnsureDemoCashier(Session session)
    {
        if (session.Query<WebSysUserDetail>().Any(u => !u.Disabled && u.AccessPin != null && u.AccessPin != string.Empty))
        {
            return false;
        }

        WebSysUserProfile profile = session.GetObjectByKey<WebSysUserProfile>(DemoProfileOid)
            ?? new WebSysUserProfile(session) { Oid = DemoProfileOid, Designation = "Демо кассир", Disabled = false };

        foreach ((string token, Guid oid, string name) in DemoPermissions)
        {
            WebSysUserPermissionItem item = session.Query<WebSysUserPermissionItem>().FirstOrDefault(i => i.Token == token)
                ?? new WebSysUserPermissionItem(session) { Oid = oid, Token = token, Designation = name, Disabled = false };
            Guid itemOid = item.Oid;
            bool granted = session.Query<WebSysUserPermissionProfile>().Any(p =>
                p.UserProfile != null && p.UserProfile.Oid == DemoProfileOid &&
                p.PermissionItem != null && p.PermissionItem.Oid == itemOid);
            if (!granted)
            {
                _ = new WebSysUserPermissionProfile(session)
                {
                    Oid = Guid.NewGuid(),
                    Granted = true,
                    UserProfile = profile,
                    PermissionItem = item,
                    Disabled = false
                };
            }
        }

        WebSysUserDetail? user = session.GetObjectByKey<WebSysUserDetail>(DemoCashierOid);
        if (user == null)
        {
            uint code = (session.Query<WebSysUserDetail>().OrderByDescending(u => u.Code).Select(u => (uint?)u.Code).FirstOrDefault() ?? 0) + 10;
            user = new WebSysUserDetail(session)
            {
                Oid = DemoCashierOid,
                Code = code,
                CodeInternal = DemoCashierOid.ToString()[..30],
                Name = "Демо кассир"
            };
        }

        user.AccessPin = PinHasher.Hash(DemoCashierPin);
        user.PasswordReset = false;
        user.Profile = profile;
        user.Disabled = false;
        return true;
    }

    /// <summary>LogicPOS ships with the unit «Kg»; Code, Designation and Acronym are unique there.</summary>
    private static WebCfgUnitMeasure EnsureKilogram(Session session)
    {
        List<WebCfgUnitMeasure> units = session.Query<WebCfgUnitMeasure>().ToList();
        WebCfgUnitMeasure? kg = units.FirstOrDefault(u => PosUnit.From(u.Acronym).Label == "кг");
        if (kg == null)
        {
            uint code = units.Select(u => u.Code).DefaultIfEmpty(0u).Max() + 10;
            kg = new WebCfgUnitMeasure(session)
            {
                Oid = Guid.NewGuid(),
                Ord = code,
                Code = code,
                Designation = "Килограмм",
                Acronym = "Kg"
            };
        }

        return kg;
    }

    private static int EnsureArticle(
        Session session,
        Guid oid,
        string code,
        string name,
        string barcode,
        decimal price,
        WebFinWarehouse warehouse,
        WebCfgUnitMeasure? unit = null)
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
                UnitMeasure = unit,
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
