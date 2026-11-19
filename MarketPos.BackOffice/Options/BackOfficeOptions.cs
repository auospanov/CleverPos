namespace MarketPos.BackOffice.Options;

public class BackOfficeOptions
{
    public const string SectionName = "BackOffice";

    /// <summary>License.Api base URL for resolving company POS connections.</summary>
    public string LicenseApiBaseUrl { get; set; } = "http://localhost:5280";

    public string AdminApiKey { get; set; } = "change-me-admin-key";

    /// <summary>MarketPos.LocalAgent on the till PC (printers / terminal LAN).</summary>
    public string LocalAgentBaseUrl { get; set; } = "http://127.0.0.1:5179";

    /// <summary>Local/dev company used until owner login is wired.</summary>
    public DevTenantOptions? DevTenant { get; set; }
}

public class DevTenantOptions
{
    public Guid LicenseId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public string CompanyName { get; set; } = "Local Dev Company";
    public string PosProvider { get; set; } = "MySql";

    /// <summary>
    /// XPO connection string to the company POS database (same schema as thick client).
    /// Example MySQL: XpoProvider=MySql;server=127.0.0.1;user id=root;password=...;database=marketpos_dev;CharSet=utf8;SslMode=none
    /// Example SQLite: XpoProvider=SQLite;Data Source=C:\Data\marketposdb.db
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;
}
