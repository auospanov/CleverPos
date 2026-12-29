using MarketPos.BackOffice.Services.Agents;
using Microsoft.AspNetCore.SignalR;

namespace MarketPos.BackOffice.Services;

/// <summary>
/// Calls the LocalAgent of the selected company over SignalR (agent keeps an outbound
/// connection to <see cref="AgentHub"/>). Circuit-scoped: remembers which till is selected.
/// </summary>
public sealed class LocalAgentClient
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    // Customer has to tap / insert the card — give the terminal time.
    private static readonly TimeSpan ChargeTimeout = TimeSpan.FromSeconds(120);

    private readonly ICompanyTenantContext _tenant;
    private readonly AgentRegistry _registry;
    private readonly IHubContext<AgentHub> _hub;
    private readonly ILogger<LocalAgentClient> _logger;

    public LocalAgentClient(
        ICompanyTenantContext tenant,
        AgentRegistry registry,
        IHubContext<AgentHub> hub,
        ILogger<LocalAgentClient> logger)
    {
        _tenant = tenant;
        _registry = registry;
        _hub = hub;
        _logger = logger;
    }

    /// <summary>Till chosen by the cashier; null = first online agent of the company.</summary>
    public Guid? SelectedDeviceId { get; set; }

    public IReadOnlyList<AgentConnectionInfo> OnlineAgents =>
        _tenant.LicenseId is Guid lic ? _registry.ForLicense(lic) : Array.Empty<AgentConnectionInfo>();

    public AgentConnectionInfo? Current =>
        _tenant.LicenseId is Guid lic ? _registry.Find(lic, SelectedDeviceId) : null;

    public bool IsOnline => Current != null;

    public Task<AgentHealth?> GetHealthAsync(CancellationToken ct) =>
        CallAsync<AgentHealth>(AgentMethods.Health, null, DefaultTimeout, ct);

    public async Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken ct)
    {
        AgentPrinters? result = await CallAsync<AgentPrinters>(AgentMethods.Printers, null, DefaultTimeout, ct)
            .ConfigureAwait(false);
        return result?.Printers ?? new List<string>();
    }

    public async Task<PrintResult> PrintTextAsync(string? printerName, string? text, CancellationToken ct) =>
        await CallAsync<PrintResult>(AgentMethods.PrintText, new PrintTextRequest(printerName, text), DefaultTimeout, ct)
            .ConfigureAwait(false)
        ?? new PrintResult(false, OfflineMessage, null);

    public async Task<PrintResult> PrintReceiptAsync(ReceiptDocument receipt, CancellationToken ct) =>
        await CallAsync<PrintResult>(AgentMethods.PrintReceipt, new PrintReceiptRequest(null, receipt), DefaultTimeout, ct)
            .ConfigureAwait(false)
        ?? new PrintResult(false, OfflineMessage, null);

    public async Task<PrintResult> PrintReportAsync(ReportDocument report, CancellationToken ct) =>
        await CallAsync<PrintResult>(AgentMethods.PrintReport, new PrintReportRequest(null, report), DefaultTimeout, ct)
            .ConfigureAwait(false)
        ?? new PrintResult(false, OfflineMessage, null);

    public async Task<FiscalShiftResult> FiscalMoneyAsync(decimal amount, bool deposit, string reference, CancellationToken ct) =>
        await CallAsync<FiscalShiftResult>(AgentMethods.FiscalMoney, new FiscalMoneyRequest(amount, deposit, reference), DefaultTimeout, ct)
            .ConfigureAwait(false)
        ?? new FiscalShiftResult(false, false, OfflineMessage, null);

    public async Task<FiscalShiftResult> FiscalZReportAsync(CancellationToken ct) =>
        await CallAsync<FiscalShiftResult>(AgentMethods.FiscalZReport, null, DefaultTimeout, ct).ConfigureAwait(false)
        ?? new FiscalShiftResult(false, false, OfflineMessage, null);

    /// <summary>Card refund. No answer is NOT a success: the caller must treat money as not returned.</summary>
    public async Task<TerminalChargeResult> RefundTerminalAsync(decimal amount, string currency, string? originalRrn, string? reference, CancellationToken ct)
    {
        if (!IsOnline)
        {
            return new TerminalChargeResult(false, OfflineMessage, null, amount, false);
        }

        return await CallAsync<TerminalChargeResult>(
                   AgentMethods.TerminalRefund,
                   new TerminalRefundRequest(amount, currency, originalRrn, reference),
                   ChargeTimeout,
                   ct)
               .ConfigureAwait(false)
               ?? new TerminalChargeResult(
                   false,
                   "Нет ответа от агента/терминала. Проверьте чек терминала: если возврат прошёл, не повторяйте его.",
                   null,
                   amount,
                   false);
    }

    public async Task<TerminalPingResult> PingTerminalAsync(CancellationToken ct) =>
        await CallAsync<TerminalPingResult>(AgentMethods.TerminalPing, null, DefaultTimeout, ct).ConfigureAwait(false)
        ?? new TerminalPingResult(false, null, 0, OfflineMessage);

    public async Task<TerminalChargeResult> ChargeTerminalAsync(decimal amount, string currency, string? reference, CancellationToken ct)
    {
        if (!IsOnline)
        {
            return new TerminalChargeResult(false, OfflineMessage, null, amount, false);
        }

        TerminalChargeResult? result = await CallAsync<TerminalChargeResult>(
                AgentMethods.TerminalCharge,
                new TerminalChargeRequest(amount, currency, reference),
                ChargeTimeout,
                ct)
            .ConfigureAwait(false);

        // The request reached the agent but no answer came back: the terminal may have charged.
        return result ?? new TerminalChargeResult(
            false,
            "Нет ответа от агента/терминала. Проверьте чек терминала, прежде чем повторять оплату.",
            null,
            amount,
            false);
    }

    public async Task<TerminalCancelResult> CancelChargeAsync(string rrn, decimal amount, string currency, CancellationToken ct) =>
        await CallAsync<TerminalCancelResult>(
                AgentMethods.TerminalCancel,
                new TerminalCancelRequest(rrn, amount, currency),
                ChargeTimeout,
                ct)
            .ConfigureAwait(false)
        ?? new TerminalCancelResult(false, OfflineMessage);

    public async Task<FiscalResult> FiscalSaleAsync(FiscalRequest request, CancellationToken ct) =>
        await CallAsync<FiscalResult>(AgentMethods.FiscalSale, request, DefaultTimeout, ct).ConfigureAwait(false)
        ?? new FiscalResult(false, false, OfflineMessage, null, null);

    public async Task<FiscalResult> FiscalReturnAsync(FiscalRequest request, CancellationToken ct) =>
        await CallAsync<FiscalResult>(AgentMethods.FiscalReturn, request, DefaultTimeout, ct).ConfigureAwait(false)
        ?? new FiscalResult(false, false, OfflineMessage, null, null);

    private const string OfflineMessage = "LocalAgent не подключён";

    /// <summary>Returns null when no agent is online or the call failed (logged).</summary>
    private async Task<T?> CallAsync<T>(string method, object? arg, TimeSpan timeout, CancellationToken ct)
        where T : class
    {
        AgentConnectionInfo? agent = Current;
        if (agent == null)
        {
            return null;
        }

        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            ISingleClientProxy client = _hub.Clients.Client(agent.ConnectionId);
            return arg == null
                ? await client.InvokeAsync<T>(method, cts.Token).ConfigureAwait(false)
                : await client.InvokeAsync<T>(method, arg, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Agent call {Method} to {Device} failed", method, agent.DeviceName);
            return null;
        }
    }
}
