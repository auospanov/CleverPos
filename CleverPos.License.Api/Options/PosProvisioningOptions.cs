namespace CleverPos.License.Api.Options;

public class PosProvisioningOptions
{
    public const string SectionName = "PosProvisioning";

    public bool Enabled { get; set; } = true;

    /// <summary>MySQL server connection without a company database (CREATE DATABASE rights required).</summary>
    public string AdminConnectionString { get; set; } = string.Empty;

    /// <summary>Relative to ContentRoot or absolute. Default: copied MySQL schema next to the API.</summary>
    public string SchemaScriptPath { get; set; } = "Provisioning/databaseschema.sql";

    /// <summary>Use {database} placeholder for the company schema name.</summary>
    public string XpoConnectionStringTemplate { get; set; } =
        "XpoProvider=MySql;server=127.0.0.1;user id=root;password=Asd+12345678;database={database};CharSet=utf8;SslMode=none;Allow Public Key Retrieval=true";

    public string DatabaseNamePrefix { get; set; } = "marketpos_";
}
