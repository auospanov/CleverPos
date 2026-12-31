using System.Collections.Concurrent;
using MarketPos.BackOffice.Services.Agents;
using MarketPos.BackOffice.Services.App;

namespace MarketPos.BackOffice.Services;

/// <summary>
/// Companies whose POS was opened since the server started (connection strings only come with a signed-in owner),
/// and news about their OFD queue for the open POS screens.
/// </summary>
public sealed class FiscalQueueMonitor
{
    private readonly ConcurrentDictionary<Guid, CompanyTenantInfo> _companies = new();

    /// <summary>A receipt of this license was sent, or an attempt failed.</summary>
    public event Action<Guid>? Changed;

    public IReadOnlyCollection<CompanyTenantInfo> Companies => _companies.Values.ToList();

    public void Remember(ICompanyTenantContext tenant)
    {
        if (tenant is { LicenseId: Guid license, ConnectionString: string cs })
        {
            _companies[license] = new CompanyTenantInfo(license, tenant.CompanyName ?? string.Empty, cs, tenant.PosProvider ?? "MySql");
        }
    }

    public void Notify(Guid licenseId) => Changed?.Invoke(licenseId);
}

/// <summary>Resends receipts waiting for the OFD: every minute, and soon after an agent comes online.</summary>
public sealed class FiscalRetryWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly FiscalQueueMonitor _monitor;
    private readonly AgentRegistry _registry;
    private readonly ILogger<FiscalRetryWorker> _logger;
    private readonly SemaphoreSlim _wake = new(0, 1);

    public FiscalRetryWorker(
        IServiceScopeFactory scopes,
        FiscalQueueMonitor monitor,
        AgentRegistry registry,
        ILogger<FiscalRetryWorker> logger)
    {
        _scopes = scopes;
        _monitor = monitor;
        _registry = registry;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _registry.Changed += OnAgentsChanged;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await _wake.WaitAsync(Interval, stoppingToken);

                // In parallel: a till that does not answer must not hold up other companies.
                await Task.WhenAll(_monitor.Companies
                    .Where(c => _registry.ForLicense(c.LicenseId).Count > 0)
                    .Select(c => SendAsync(c, stoppingToken)));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _registry.Changed -= OnAgentsChanged;
        }
    }

    private void OnAgentsChanged(Guid licenseId)
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signalled.
        }
    }

    private async Task SendAsync(CompanyTenantInfo company, CancellationToken ct)
    {
        // Off the caller: database calls are synchronous.
        await Task.Yield();
        try
        {
            using IServiceScope scope = _scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICompanyTenantContext>()
                .Select(company.LicenseId, company.CompanyName, company.ConnectionString, company.PosProvider);
            FiscalBatchResult r = await scope.ServiceProvider.GetRequiredService<IFiscalReceiptService>()
                .SendPendingAsync(null, force: false, ct);
            if (r.Sent + r.Failed > 0)
            {
                _logger.LogInformation("OFD queue of {License}: {Sent} sent, {Failed} failed ({Error})",
                    company.LicenseId, r.Sent, r.Failed, r.Error);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "OFD queue of {License} could not be processed", company.LicenseId);
        }
    }
}
