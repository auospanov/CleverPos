using System.Security.Claims;
using CleverPos.License.Api.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CleverPos.License.Api.Controllers;

[ApiController]
[Route("api/backoffice/tenants")]
public class BackOfficeTenantsController : ControllerBase
{
    private readonly CompanyPosCatalogService _catalog;
    private readonly PosProvisioningService _provisioning;

    public BackOfficeTenantsController(CompanyPosCatalogService catalog, PosProvisioningService provisioning)
    {
        _catalog = catalog;
        _provisioning = provisioning;
    }

    /// <summary>Companies (licenses) available to the logged-in owner, with POS DB routing info.</summary>
    [HttpGet]
    [Authorize(AuthenticationSchemes =
        OwnerAuthService.OwnerCookieScheme + "," +
        OwnerAuthService.OwnerJwtScheme)]
    public async Task<IActionResult> ListForOwner(CancellationToken ct)
    {
        if (!TryGetOwnerId(out Guid ownerId))
        {
            return Unauthorized();
        }

        IReadOnlyList<CompanyPosTenantDto> tenants = await _catalog.GetTenantsForOwnerAsync(ownerId, ct)
            .ConfigureAwait(false);
        // Never return raw connection strings to browser clients — strip for this endpoint.
        foreach (CompanyPosTenantDto t in tenants)
        {
            t.PosConnectionString = null;
        }

        return Ok(tenants);
    }

    /// <summary>
    /// Server-side resolve: returns connection string for BackOffice host.
    /// Protected by admin API key header (same host / trusted service).
    /// </summary>
    [HttpGet("{licenseId:guid}/connection")]
    [AllowAnonymous]
    public async Task<IActionResult> GetConnection(
        Guid licenseId,
        [FromHeader(Name = "X-Admin-Api-Key")] string? apiKey,
        CancellationToken ct)
    {
        string expected = HttpContext.RequestServices
            .GetRequiredService<IConfiguration>()["AdminApiKey"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(expected) ||
            !string.Equals(apiKey, expected, StringComparison.Ordinal))
        {
            return Unauthorized(new { message = "Invalid admin API key." });
        }

        CompanyPosTenantDto? tenant = await _catalog.GetTenantAsync(licenseId, ct).ConfigureAwait(false);
        if (tenant == null)
        {
            return NotFound();
        }

        if (!tenant.HasPosConnection)
        {
            return NotFound(new { message = "POS connection not configured for this company." });
        }

        return Ok(tenant);
    }

    /// <summary>
    /// Owner-scoped resolve: connection string only if the caller owns the license.
    /// Used by MarketPos.Web server (Bearer JWT), never for anonymous browsers.
    /// </summary>
    [HttpGet("{licenseId:guid}/connection-for-owner")]
    [Authorize(AuthenticationSchemes =
        OwnerAuthService.OwnerCookieScheme + "," +
        OwnerAuthService.OwnerJwtScheme)]
    public async Task<IActionResult> GetConnectionForOwner(Guid licenseId, CancellationToken ct)
    {
        if (!TryGetOwnerId(out Guid ownerId))
        {
            return Unauthorized();
        }

        IReadOnlyList<CompanyPosTenantDto> owned = await _catalog.GetTenantsForOwnerAsync(ownerId, ct)
            .ConfigureAwait(false);
        if (owned.All(t => t.LicenseId != licenseId))
        {
            return Forbid();
        }

        CompanyPosTenantDto? tenant = await _catalog.GetTenantAsync(licenseId, ct).ConfigureAwait(false);
        if (tenant == null)
        {
            return NotFound();
        }

        if (!tenant.HasPosConnection)
        {
            return NotFound(new { message = "POS connection not configured for this company." });
        }

        return Ok(tenant);
    }

    public class UpsertPosConnectionRequest
    {
        public string? PosDatabaseName { get; set; }
        public string? PosConnectionString { get; set; }
        public string PosProvider { get; set; } = "MySql";
        public bool PosProvisioned { get; set; }
    }

    [HttpPut("{licenseId:guid}/connection")]
    [Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
    public async Task<IActionResult> UpsertConnection(
        Guid licenseId,
        [FromBody] UpsertPosConnectionRequest body,
        CancellationToken ct)
    {
        (bool ok, string message) = await _catalog.UpsertPosConnectionAsync(
                licenseId,
                body.PosDatabaseName,
                body.PosConnectionString,
                body.PosProvider,
                body.PosProvisioned,
                ct)
            .ConfigureAwait(false);
        if (!ok)
        {
            return NotFound(new { message });
        }

        return Ok(new { message });
    }

    public class ProvisionRequest
    {
        public string? DatabaseName { get; set; }
        public bool Force { get; set; }
    }

    /// <summary>
    /// Creates MySQL database for the company, applies POS schema (no demo seed),
    /// stores XPO connection on the license. Admin API key required.
    /// </summary>
    [HttpPost("{licenseId:guid}/provision")]
    [AllowAnonymous]
    public async Task<IActionResult> Provision(
        Guid licenseId,
        [FromBody] ProvisionRequest? body,
        [FromHeader(Name = "X-Admin-Api-Key")] string? apiKey,
        CancellationToken ct)
    {
        string expected = HttpContext.RequestServices
            .GetRequiredService<IConfiguration>()["AdminApiKey"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(expected) ||
            !string.Equals(apiKey, expected, StringComparison.Ordinal))
        {
            return Unauthorized(new { message = "Invalid admin API key." });
        }

        body ??= new ProvisionRequest();
        (bool ok, string message, string? databaseName, string? xpoCs) =
            await _provisioning.ProvisionAsync(licenseId, body.DatabaseName, body.Force, ct)
                .ConfigureAwait(false);

        if (!ok)
        {
            return BadRequest(new { message, databaseName });
        }

        return Ok(new
        {
            message,
            databaseName,
            // Returned only to trusted callers with admin key (BackOffice server / ops).
            posConnectionString = xpoCs,
            posProvisioned = true
        });
    }

    private bool TryGetOwnerId(out Guid ownerId)
    {
        ownerId = Guid.Empty;
        string? id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(id, out ownerId);
    }
}
