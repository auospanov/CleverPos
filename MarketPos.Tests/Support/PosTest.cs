using DevExpress.Xpo.DB;
using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MarketPos.Tests.Support;

/// <summary>
/// A shop with its own database: coffee (A, 700, 10 pcs) and tea (B, 333.33, 5 pcs), a senior and a junior
/// cashier, two tills with closed shifts. xUnit creates a new one for every test.
/// </summary>
public abstract class PosTest : IDisposable
{
    private readonly Lazy<Dictionary<string, Guid>> _articles;

    protected PosTest(bool emptyDatabase = false)
    {
        ConnectionString = TestDatabase.NewCopy(emptyDatabase);
        Tenant = new CompanyTenantContext();
        Tenant.Select(Guid.NewGuid(), "Test", ConnectionString, "MySql");
        Xpo = new ScopedXpoSession(Tenant, new XpoDataLayerCache());

        IOptions<BackOfficeOptions> options = Options.Create(new BackOfficeOptions());
        Clock = new BusinessClock(options, NullLogger<BusinessClock>.Instance);
        Sales = new SaleAppService(Xpo, Clock, options, NullLogger<SaleAppService>.Instance);
        Returns = new ReturnAppService(Xpo, Clock, NullLogger<ReturnAppService>.Instance);
        Shifts = new ShiftAppService(Xpo, Clock, NullLogger<ShiftAppService>.Instance);
        Auth = new CashierAuthService(Xpo, Clock, NullLogger<CashierAuthService>.Instance);
        Fiscal = new FiscalReceiptService(Xpo, Tenant, Agent, Monitor, Clock, NullLogger<FiscalReceiptService>.Instance);

        _articles = new(() => Sales.SearchArticles(null).ToDictionary(a => a.Code, a => a.Oid));
        if (!emptyDatabase)
        {
            Warehouse = Sales.ListWarehouses()[0].Oid;
            Till = Shifts.EnsureDeviceTill(Device, "Касса 1").Oid;
            BrowserTill = Shifts.EnsureBrowserTill().Oid;
        }
    }

    protected static Guid SeniorOid => TestDatabase.Senior;
    protected static Guid JuniorOid => TestDatabase.Junior;
    protected static Guid LockableOid => TestDatabase.Lockable;
    protected static Guid DismissedOid => TestDatabase.Dismissed;

    protected static PosActor Senior => new(SeniorOid);
    protected static PosActor Junior => new(JuniorOid);
    protected static PosActor JuniorApproved => new(JuniorOid, SeniorOid);

    protected string ConnectionString { get; }
    protected CompanyTenantContext Tenant { get; }
    protected ScopedXpoSession Xpo { get; }
    protected BusinessClock Clock { get; }
    protected SaleAppService Sales { get; }
    protected ReturnAppService Returns { get; }
    protected ShiftAppService Shifts { get; }
    protected CashierAuthService Auth { get; }
    protected FiscalReceiptService Fiscal { get; }
    protected FiscalQueueMonitor Monitor { get; } = new();
    private protected FakeAgent Agent { get; } = new();

    protected Guid Device { get; } = Guid.NewGuid();
    protected Guid Warehouse { get; }

    /// <summary>The till with a LocalAgent.</summary>
    protected Guid Till { get; }
    protected Guid BrowserTill { get; }

    protected decimal Cash => Shifts.GetState(Till).ExpectedCash;
    protected ShiftReport Report => Shifts.BuildReport(Shifts.GetState(Till).PeriodOid!.Value)!;

    protected Guid Article(string code) => _articles.Value[code];

    protected UnitOfWork Db() => new(Xpo.Session.DataLayer);

    protected decimal Stock(string code)
    {
        using UnitOfWork u = Db();
        return u.Query<WebFinArticleWarehouse>().Where(s => s.Article!.Code == code).Sum(s => s.Quantity);
    }

    protected Guid OpenShift(decimal cash = 0m, Guid? till = null)
    {
        ShiftOpResult opened = Shifts.OpenShift(till ?? Till, cash, null, Senior);
        Check(opened.Ok, "shift opened: " + opened.Message);
        return opened.PeriodOid!.Value;
    }

    protected static SaleLineRequest Line(Guid article, decimal quantity, SaleDiscount? discount = null) =>
        new() { ArticleOid = article, Quantity = quantity, Discount = discount };

    protected SaleLineRequest Line(string code, decimal quantity, SaleDiscount? discount = null) =>
        Line(Article(code), quantity, discount);

    protected SaleQuote Quote(string payment, SaleDiscount? discount, params SaleLineRequest[] lines)
    {
        SaleRequest request = new() { WarehouseOid = Warehouse, PaymentToken = payment, Discount = discount };
        request.Lines.AddRange(lines);
        return Sales.PrepareSale(request);
    }

    protected SaleQuote Quote(string payment, params SaleLineRequest[] lines) => Quote(payment, null, lines);

    protected SaleResult Complete(SaleQuote quote, string? rrn = null, Guid? till = null, PosActor? actor = null) =>
        Sales.CompleteSale(quote, rrn, till ?? Till, actor ?? Senior);

    /// <summary>A sale that must succeed.</summary>
    protected SaleResult Sell(string payment = "MONEY", string? rrn = null, Guid? till = null, string code = "A", decimal quantity = 1)
    {
        SaleResult sale = Complete(Quote(payment, Line(code, quantity)), rrn, till);
        Check(sale.Ok, "sale saved: " + sale.Message);
        return sale;
    }

    protected ReturnQuote QuoteReturn(SaleResult sale, string reason, params (Guid Article, decimal Quantity)[] lines)
    {
        ReturnRequest request = new() { SaleOid = sale.DocumentOid!.Value, Reason = reason };
        request.Lines.AddRange(lines.Select(l => new ReturnLineRequest { ArticleOid = l.Article, Quantity = l.Quantity }));
        return Returns.PrepareReturn(request);
    }

    protected ReturnQuote QuoteReturn(SaleResult sale, string code, decimal quantity) =>
        QuoteReturn(sale, "брак", (Article(code), quantity));

    protected ReturnResult Complete(ReturnQuote quote, PosActor? actor = null) =>
        Returns.CompleteReturn(quote, Till, actor ?? Senior);

    protected FiscalMark Mark(Guid? document)
    {
        using UnitOfWork u = Db();
        return FiscalMark.Parse(u.GetObjectByKey<WebFinDocumentFinanceMaster>(document!.Value)!.Notes);
    }

    protected (Guid Cheese, Guid Broken) AddWeighedGoods()
    {
        Guid cheese = Guid.NewGuid(), broken = Guid.NewGuid();
        using UnitOfWork u = Db();
        WebCfgUnitMeasure kg = new(u) { Oid = Guid.NewGuid(), Ord = 20, Code = 20, Designation = "Quilograma", Acronym = "Kg" };
        _ = new WebFinArticle(u) { Oid = cheese, Code = "CH", Designation = "Сыр", Price1 = 4199.99m, UnitMeasure = kg };
        _ = new WebFinArticle(u) { Oid = broken, Code = "SW", Designation = "Весы без единицы", Price1 = 100m, UseWeighingBalance = true };
        u.CommitChanges();
        return (cheese, broken);
    }

    public void Dispose()
    {
        IDataLayer layer = Xpo.Session.DataLayer;
        Xpo.Dispose();
        ((layer as DevExpress.Xpo.Helpers.BaseDataLayer)?.ConnectionProvider as ConnectionProviderSql)?.Connection.Close(); // Dispose leaves it open, and the file locked
        layer.Dispose();
        TestDatabase.Drop(ConnectionString);
        GC.SuppressFinalize(this);
    }
}
