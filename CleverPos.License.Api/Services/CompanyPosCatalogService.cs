using CleverPos.License.Api.Data;
using CleverPos.License.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CleverPos.License.Api.Services;

/// <summary>
/// P0: maps owner-linked licenses to per-company POS database connections for web BackOffice.
/// </summary>
public class CompanyPosCatalogService
{
    private readonly LicenseDbContext _db;

    public CompanyPosCatalogService(LicenseDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<CompanyPosTenantDto>> GetTenantsForOwnerAsync(Guid ownerId, CancellationToken ct)
    {
        List<OwnerLicenseLink> links = await _db.OwnerLicenseLinks
            .AsNoTracking()
            .Include(l => l.License)
            .Where(l => l.OwnerId == ownerId)
            .OrderBy(l => l.License.CompanyName)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return links
            .Where(l => l.License.IsActive)
            .Select(l => ToDto(l.License, l.Role))
            .ToList();
    }

    public async Task<CompanyPosTenantDto?> GetTenantAsync(Guid licenseId, CancellationToken ct)
    {
        LicenseRecord? license = await _db.Licenses
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == licenseId, ct)
            .ConfigureAwait(false);
        return license == null ? null : ToDto(license, role: null);
    }

    public async Task<(bool Ok, string Message)> UpsertPosConnectionAsync(
        Guid licenseId,
        string? databaseName,
        string? connectionString,
        string provider,
        bool provisioned,
        CancellationToken ct)
    {
        LicenseRecord? license = await _db.Licenses
            .FirstOrDefaultAsync(l => l.Id == licenseId, ct)
            .ConfigureAwait(false);
        if (license == null)
        {
            return (false, "License not found.");
        }

        license.PosDatabaseName = string.IsNullOrWhiteSpace(databaseName) ? null : databaseName.Trim();
        license.PosConnectionString = string.IsNullOrWhiteSpace(connectionString) ? null : connectionString.Trim();
        license.PosProvider = string.IsNullOrWhiteSpace(provider) ? "MySql" : provider.Trim();
        license.PosProvisioned = provisioned;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return (true, "ok");
    }

    private static CompanyPosTenantDto ToDto(LicenseRecord license, string? role)
    {
        return new CompanyPosTenantDto
        {
            LicenseId = license.Id,
            LicenseKey = license.LicenseKey,
            CompanyName = license.CompanyName ?? license.LicenseKey,
            Bin = license.Bin,
            Role = role,
            PosDatabaseName = license.PosDatabaseName,
            PosProvider = license.PosProvider,
            PosProvisioned = license.PosProvisioned,
            HasPosConnection = !string.IsNullOrWhiteSpace(license.PosConnectionString),
            // Connection string only for trusted server-to-server / same-host BackOffice — not for browsers.
            PosConnectionString = license.PosConnectionString
        };
    }
}

public class CompanyPosTenantDto
{
    public Guid LicenseId { get; set; }
    public string LicenseKey { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string? Bin { get; set; }
    public string? Role { get; set; }
    public string? PosDatabaseName { get; set; }
    public string PosProvider { get; set; } = "MySql";
    public bool PosProvisioned { get; set; }
    public bool HasPosConnection { get; set; }
    public string? PosConnectionString { get; set; }
}
