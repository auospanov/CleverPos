namespace MarketPos.BackOffice.Options;

public class BackOfficeOptions
{
    public const string SectionName = "BackOffice";

    /// <summary>License.Api base URL for resolving company POS connections.</summary>
    public string LicenseApiBaseUrl { get; set; } = "http://localhost:5280";

    public string AdminApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Demo company, demo seed, provisioning and admin-key lookup in the UI.
    /// Off by default; never enable on a public server.
    /// </summary>
    public bool EnableDevTools { get; set; }

    /// <summary>Time zone for document dates (container clock is UTC).</summary>
    public string TimeZoneId { get; set; } = "Asia/Almaty";

    /// <summary>POS locks and asks the cashier PIN again after this many idle minutes (0 = never).</summary>
    public int CashierIdleLockMinutes { get; set; } = 15;

    /// <summary>
    /// Largest discount (percent of a line, all discounts together) a cashier gives on their own. More needs the LogicPOS
    /// right TICKETLIST_CHANGE_PRICE or a supervisor PIN. 0 = any discount does.
    /// </summary>
    public decimal CashierDiscountLimitPercent { get; set; } = 10m;

    /// <summary>Folder for ASP.NET data-protection keys so login cookies survive restarts.</summary>
    public string? DataProtectionKeysPath { get; set; }

    /// <summary>Local/dev company, used only when <see cref="EnableDevTools"/> is on.</summary>
    public DevTenantOptions? DevTenant { get; set; }
}

public class DevTenantOptions
{
    public Guid LicenseId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public string CompanyName { get; set; } = "Local Dev Company";
    public string PosProvider { get; set; } = "MySql";

    /// <summary>
    /// XPO connection string to the company POS database (same schema as thick client).
    /// Example MySQL: XpoProvider=MySql;server=127.0.0.1;user id=...;password=...;database=marketpos_dev;CharSet=utf8;SslMode=none
    /// Example SQLite: XpoProvider=SQLite;Data Source=C:\Data\marketposdb.db
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;
}

/// <summary>Signing of LocalAgent tokens (SignalR hub authentication).</summary>
public class AgentAuthOptions
{
    public const string SectionName = "AgentAuth";

    public string Issuer { get; set; } = "marketpos-web";
    public string Audience { get; set; } = "marketpos-agent";
    public string SigningKey { get; set; } = string.Empty;
    public int TokenLifetimeDays { get; set; } = 365;
}
