using System.ComponentModel.DataAnnotations;

namespace CleverPos.License.Api.Models;

public class LicenseRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [MaxLength(128)]
    public string LicenseKey { get; set; } = string.Empty;

    [MaxLength(256)]
    public string? CompanyName { get; set; }

    /// <summary>БИН/ИИН компании (реквизит, не ключ API).</summary>
    [MaxLength(12)]
    public string? Bin { get; set; }

    public int MaxActivations { get; set; } = 1;

    public DateTime? ExpiresAtUtc { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Operational POS database for web BackOffice (one MySQL schema per company).
    /// XPO connection string, e.g. XpoProvider=MySql;server=...;database=marketpos_acme;...
    /// </summary>
    [MaxLength(1024)]
    public string? PosConnectionString { get; set; }

    /// <summary>Logical DB name for display / provisioning (e.g. marketpos_acme).</summary>
    [MaxLength(128)]
    public string? PosDatabaseName { get; set; }

    /// <summary>MySql | SQLite — how PosConnectionString should be interpreted.</summary>
    [MaxLength(32)]
    public string PosProvider { get; set; } = "MySql";

    public bool PosProvisioned { get; set; }

    public ICollection<LicenseActivation> Activations { get; set; } = new List<LicenseActivation>();

    public ICollection<LicensePayment> Payments { get; set; } = new List<LicensePayment>();

    public ICollection<OwnerLicenseLink> OwnerLinks { get; set; } = new List<OwnerLicenseLink>();
}
