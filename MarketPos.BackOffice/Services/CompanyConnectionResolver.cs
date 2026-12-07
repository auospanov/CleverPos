using System.Net.Http.Headers;
using System.Net.Http.Json;
using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Options;

namespace MarketPos.BackOffice.Services;

public sealed class CompanyConnectionResolver
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly BackOfficeOptions _options;

    public CompanyConnectionResolver(IHttpClientFactory httpClientFactory, IOptions<BackOfficeOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public bool TryGetDevTenant(out CompanyTenantInfo info)
    {
        info = default!;
        DevTenantOptions? dev = _options.DevTenant;
        if (!_options.EnableDevTools || dev == null || string.IsNullOrWhiteSpace(dev.ConnectionString))
        {
            return false;
        }

        info = new CompanyTenantInfo(
            dev.LicenseId,
            dev.CompanyName,
            dev.ConnectionString.Trim(),
            string.IsNullOrWhiteSpace(dev.PosProvider) ? "MySql" : dev.PosProvider);
        return true;
    }

    public async Task<IReadOnlyList<OwnerTenantListItem>> ListOwnerTenantsAsync(string accessToken, CancellationToken ct)
    {
        HttpClient client = _httpClientFactory.CreateClient("license-api");
        using HttpRequestMessage request = new(HttpMethod.Get, "api/backoffice/tenants");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return Array.Empty<OwnerTenantListItem>();
        }

        List<OwnerTenantPayload>? payload = await response.Content
            .ReadFromJsonAsync<List<OwnerTenantPayload>>(cancellationToken: ct)
            .ConfigureAwait(false);
        if (payload == null)
        {
            return Array.Empty<OwnerTenantListItem>();
        }

        return payload
            .Select(p => new OwnerTenantListItem(
                p.LicenseId,
                p.CompanyName ?? p.LicenseKey ?? p.LicenseId.ToString("D"),
                p.LicenseKey ?? string.Empty,
                p.HasPosConnection,
                p.PosProvisioned,
                string.IsNullOrWhiteSpace(p.PosProvider) ? "MySql" : p.PosProvider))
            .ToList();
    }

    public async Task<CompanyTenantInfo?> ResolveForOwnerAsync(Guid licenseId, string accessToken, CancellationToken ct)
    {
        HttpClient client = _httpClientFactory.CreateClient("license-api");
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            $"api/backoffice/tenants/{licenseId:D}/connection-for-owner");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        LicenseTenantPayload? payload = await response.Content
            .ReadFromJsonAsync<LicenseTenantPayload>(cancellationToken: ct)
            .ConfigureAwait(false);
        if (payload == null || string.IsNullOrWhiteSpace(payload.PosConnectionString))
        {
            return null;
        }

        return new CompanyTenantInfo(
            payload.LicenseId,
            payload.CompanyName ?? payload.LicenseKey ?? licenseId.ToString("D"),
            payload.PosConnectionString,
            string.IsNullOrWhiteSpace(payload.PosProvider) ? "MySql" : payload.PosProvider);
    }

    public bool DevToolsEnabled => _options.EnableDevTools;

    /// <summary>Admin-key lookup of ANY company — dev tools only (no ownership check).</summary>
    public async Task<CompanyTenantInfo?> ResolveFromLicenseApiAsync(Guid licenseId, CancellationToken ct)
    {
        if (!_options.EnableDevTools)
        {
            return null;
        }

        HttpClient client = _httpClientFactory.CreateClient("license-api");
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            $"api/backoffice/tenants/{licenseId:D}/connection");
        request.Headers.TryAddWithoutValidation("X-Admin-Api-Key", _options.AdminApiKey);

        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        LicenseTenantPayload? payload = await response.Content
            .ReadFromJsonAsync<LicenseTenantPayload>(cancellationToken: ct)
            .ConfigureAwait(false);
        if (payload == null || string.IsNullOrWhiteSpace(payload.PosConnectionString))
        {
            return null;
        }

        return new CompanyTenantInfo(
            payload.LicenseId,
            payload.CompanyName ?? payload.LicenseKey ?? licenseId.ToString("D"),
            payload.PosConnectionString,
            string.IsNullOrWhiteSpace(payload.PosProvider) ? "MySql" : payload.PosProvider);
    }

    public async Task<(bool Ok, string Message, CompanyTenantInfo? Tenant)> ProvisionAsync(
        Guid licenseId,
        string? databaseName,
        bool force,
        CancellationToken ct)
    {
        if (!_options.EnableDevTools)
        {
            return (false, "Provisioning from the web UI is disabled (BackOffice:EnableDevTools).", null);
        }

        HttpClient client = _httpClientFactory.CreateClient("license-api");
        using HttpRequestMessage request = new(
            HttpMethod.Post,
            $"api/backoffice/tenants/{licenseId:D}/provision");
        request.Headers.TryAddWithoutValidation("X-Admin-Api-Key", _options.AdminApiKey);
        request.Content = JsonContent.Create(new { databaseName, force });

        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        ProvisionPayload? payload = await response.Content
            .ReadFromJsonAsync<ProvisionPayload>(cancellationToken: ct)
            .ConfigureAwait(false);

        string message = payload?.Message ?? response.ReasonPhrase ?? response.StatusCode.ToString();
        if (!response.IsSuccessStatusCode || payload == null || string.IsNullOrWhiteSpace(payload.PosConnectionString))
        {
            return (false, message, null);
        }

        CompanyTenantInfo tenant = new(
            licenseId,
            payload.DatabaseName ?? licenseId.ToString("D"),
            payload.PosConnectionString,
            "MySql");
        return (true, message, tenant);
    }

    private sealed class OwnerTenantPayload
    {
        public Guid LicenseId { get; set; }
        public string? LicenseKey { get; set; }
        public string? CompanyName { get; set; }
        public bool HasPosConnection { get; set; }
        public bool PosProvisioned { get; set; }
        public string? PosProvider { get; set; }
    }

    private sealed class LicenseTenantPayload
    {
        public Guid LicenseId { get; set; }
        public string? LicenseKey { get; set; }
        public string? CompanyName { get; set; }
        public string? PosConnectionString { get; set; }
        public string? PosProvider { get; set; }
    }

    private sealed class ProvisionPayload
    {
        public string? Message { get; set; }
        public string? DatabaseName { get; set; }
        public string? PosConnectionString { get; set; }
    }
}

public readonly record struct CompanyTenantInfo(
    Guid LicenseId,
    string CompanyName,
    string ConnectionString,
    string PosProvider);

public readonly record struct OwnerTenantListItem(
    Guid LicenseId,
    string CompanyName,
    string LicenseKey,
    bool HasPosConnection,
    bool PosProvisioned,
    string PosProvider);
