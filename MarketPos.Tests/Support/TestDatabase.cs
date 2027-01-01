using DevExpress.Xpo.DB;
using DevExpress.Xpo.Metadata;
using Microsoft.Data.Sqlite;

namespace MarketPos.Tests.Support;

/// <summary>
/// SQLite files in the temp folder. Schema and seed are made once per run; every test works on its own copy.
/// </summary>
internal static class TestDatabase
{
    public static readonly Guid Senior = Guid.NewGuid();
    public static readonly Guid Junior = Guid.NewGuid();
    public static readonly Guid Lockable = Guid.NewGuid();
    public static readonly Guid Dismissed = Guid.NewGuid();

    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "marketpos-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly Lazy<string> Empty = new(() => Create("template-empty.db", null));
    private static readonly Lazy<string> Shop = new(() => Create("template-shop.db", Seed));

    static TestDatabase() => AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(() =>
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(Folder, true);
    });

    /// <summary>Returns the XPO connection string of a new copy.</summary>
    public static string NewCopy(bool empty)
    {
        string file = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".db");
        File.Copy(empty ? Empty.Value : Shop.Value, file);
        return ConnectionString(file);
    }

    /// <summary>The runner may stop the process before ProcessExit has finished, so each test removes its own file.</summary>
    public static void Drop(string connectionString)
    {
        SqliteConnection.ClearAllPools();
        TryDelete(() => File.Delete(connectionString[(connectionString.IndexOf("Data Source=", StringComparison.Ordinal) + 12)..]));
    }

    private static string ConnectionString(string file) => $"XpoProvider=SQLite;Data Source={file}";

    private static string Create(string name, Action<UnitOfWork>? seed)
    {
        Directory.CreateDirectory(Folder);
        string file = Path.Combine(Folder, name);

        // The web app never creates the schema, so the test does.
        XPDictionary dictionary = new ReflectionDictionary();
        dictionary.GetDataStoreSchema(typeof(WebFinArticle).Assembly);
        IDataStore store = XpoDefault.GetConnectionProvider(
            ConnectionString(file), AutoCreateOption.DatabaseAndSchema, out IDisposable[] toDispose);
        using (IDataLayer layer = new SimpleDataLayer(dictionary, store))
        using (UnitOfWork uow = new(layer))
        {
            uow.UpdateSchema(typeof(WebFinArticle).Assembly);
            seed?.Invoke(uow);
            uow.CommitChanges();
        }

        foreach (IDisposable d in toDispose)
        {
            d.Dispose();
        }

        SqliteConnection.ClearAllPools(); // release the file before it is copied
        return file;
    }

    private static void Seed(UnitOfWork u)
    {
        WebFinWarehouse shop = new(u) { Oid = Guid.NewGuid(), Code = "W1", Designation = "Магазин", IsDefault = true };
        _ = new WebFinConfigurationPaymentMethod(u) { Oid = Guid.NewGuid(), Token = "MONEY", Designation = "Наличные" };
        _ = new WebFinConfigurationPaymentMethod(u) { Oid = Guid.NewGuid(), Token = "CARD", Designation = "Карта" };
        _ = new WebFinDocumentFinanceType(u) { Oid = Guid.NewGuid(), Acronym = "FS", Designation = "FS" };
        _ = new WebCfgConfigurationCurrency(u) { Oid = Guid.NewGuid(), Acronym = "KZT" };

        WebFinArticle coffee = new(u) { Oid = Guid.NewGuid(), Code = "A", Designation = "Кофе", Price1 = 700, Accounting = 10 };
        WebFinArticle tea = new(u) { Oid = Guid.NewGuid(), Code = "B", Designation = "Чай", Price1 = 333.33m, Accounting = 5 };
        _ = new WebFinArticleWarehouse(u) { Oid = Guid.NewGuid(), Article = coffee, Warehouse = shop, Quantity = 10 };
        _ = new WebFinArticleWarehouse(u) { Oid = Guid.NewGuid(), Article = tea, Warehouse = shop, Quantity = 5 };

        WebSysUserProfile senior = new(u) { Oid = Guid.NewGuid(), Designation = "Старший" };
        WebSysUserProfile junior = new(u) { Oid = Guid.NewGuid(), Designation = "Кассир" };
        foreach (string token in new[] { PosPermissions.Shift, PosPermissions.Return, PosPermissions.RemoveFromCart, PosPermissions.Discount })
        {
            WebSysUserPermissionItem item = new(u) { Oid = Guid.NewGuid(), Token = token, Designation = token };
            _ = new WebSysUserPermissionProfile(u) { Oid = Guid.NewGuid(), Granted = true, UserProfile = senior, PermissionItem = item };
            _ = new WebSysUserPermissionProfile(u) { Oid = Guid.NewGuid(), Granted = false, UserProfile = junior, PermissionItem = item };
        }

        _ = new WebSysUserDetail(u) { Oid = Senior, Code = 10, CodeInternal = "senior-code", Name = "Айгерім", AccessPin = PinHasher.Hash("2468"), Profile = senior };
        _ = new WebSysUserDetail(u) { Oid = Junior, Code = 20, CodeInternal = "junior-code", Name = "Болат", AccessPin = PinHasher.Hash("1357"), Profile = junior, PasswordReset = true };
        _ = new WebSysUserDetail(u) { Oid = Lockable, Code = 30, CodeInternal = "lock", Name = "Тест блок", AccessPin = "9999", Profile = junior };
        _ = new WebSysUserDetail(u) { Oid = Dismissed, Code = 40, CodeInternal = "off", Name = "Уволен", AccessPin = PinHasher.Hash("1111"), Profile = senior, Disabled = true };
        _ = new WebSysUserDetail(u) { Oid = Guid.NewGuid(), Code = 50, CodeInternal = "nopin", Name = "Без PIN", AccessPin = "" };
    }

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left to the system's temp cleanup.
        }
    }
}
