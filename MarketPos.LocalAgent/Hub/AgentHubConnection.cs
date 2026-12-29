using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Options;

namespace MarketPos.LocalAgent.Hub;

/// <summary>
/// Keeps an outbound SignalR connection to MarketPos.Web and answers server calls
/// (print, terminal, fiscal). The till needs no inbound ports.
/// </summary>
internal sealed class AgentHubConnection : BackgroundService
{
    private readonly AgentServerOptions _server;
    private readonly AgentOperations _ops;
    private readonly ILogger<AgentHubConnection> _logger;

    public AgentHubConnection(IOptions<AgentServerOptions> server, AgentOperations ops, ILogger<AgentHubConnection> logger)
    {
        _server = server.Value;
        _ops = ops;
        _logger = logger;
    }

    public static HubConnectionState State { get; private set; } = HubConnectionState.Disconnected;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_server.HubUrl) || string.IsNullOrWhiteSpace(_server.Token))
        {
            _logger.LogWarning("Server:HubUrl / Server:Token not set — running in local-only mode (no connection to MarketPos.Web).");
            return;
        }

        if (Uri.TryCreate(_server.HubUrl, UriKind.Absolute, out Uri? hubUri) &&
            hubUri.Scheme != Uri.UriSchemeHttps &&
            !hubUri.IsLoopback)
        {
            _logger.LogWarning("Server:HubUrl is not HTTPS — the agent token is sent in clear text.");
        }

        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(_server.HubUrl, o => o.AccessTokenProvider = () => Task.FromResult<string?>(_server.Token))
            .WithAutomaticReconnect(new ForeverRetryPolicy())
            .Build();

        RegisterHandlers(connection);

        connection.Reconnecting += ex =>
        {
            State = HubConnectionState.Reconnecting;
            _logger.LogWarning("Connection lost, reconnecting: {Error}", ex?.Message);
            return Task.CompletedTask;
        };
        connection.Reconnected += async _ =>
        {
            State = HubConnectionState.Connected;
            _logger.LogInformation("Reconnected to {Url}", _server.HubUrl);
            await SendHelloAsync(connection, stoppingToken).ConfigureAwait(false);
        };
        connection.Closed += _ =>
        {
            State = HubConnectionState.Disconnected;
            return Task.CompletedTask;
        };

        // Automatic reconnect only covers drops after a successful start; loop for the first connect
        // and for the case where reconnect gives up (e.g. token rejected, server down for long).
        TimeSpan delay = TimeSpan.FromSeconds(2);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (connection.State == HubConnectionState.Disconnected)
            {
                try
                {
                    await connection.StartAsync(stoppingToken).ConfigureAwait(false);
                    State = HubConnectionState.Connected;
                    delay = TimeSpan.FromSeconds(2);
                    _logger.LogInformation("Connected to {Url}", _server.HubUrl);
                    await SendHelloAsync(connection, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogWarning("Connect to {Url} failed: {Error}. Retry in {Delay}s", _server.HubUrl, ex.Message, delay.TotalSeconds);
                    await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
                    delay = TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
                    continue;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
        }

        await connection.DisposeAsync().ConfigureAwait(false);
    }

    private void RegisterHandlers(HubConnection connection)
    {
        // Server → agent calls with results (IHubContext.Clients.Client(id).InvokeAsync<T>).
        connection.On(AgentMethods.Health, () => _ops.Health());
        connection.On(AgentMethods.Printers, () => _ops.Printers());
        connection.On<PrintTextRequest, PrintResult>(AgentMethods.PrintText, req => _ops.PrintText(req));
        connection.On<PrintReceiptRequest, PrintResult>(AgentMethods.PrintReceipt, req => _ops.PrintReceipt(req));
        connection.On(AgentMethods.TerminalPing, () => _ops.PingTerminalAsync(CancellationToken.None));
        connection.On<TerminalRefundRequest, TerminalChargeResult>(
            AgentMethods.TerminalRefund, req => _ops.RefundAsync(req, CancellationToken.None));
        connection.On<TerminalChargeRequest, TerminalChargeResult>(
            AgentMethods.TerminalCharge, req => _ops.ChargeAsync(req, CancellationToken.None));
        connection.On<TerminalCancelRequest, TerminalCancelResult>(
            AgentMethods.TerminalCancel, req => _ops.CancelAsync(req, CancellationToken.None));
        connection.On<FiscalRequest, FiscalResult>(
            AgentMethods.FiscalSale, req => _ops.FiscalAsync(req, isReturn: false, CancellationToken.None));
        connection.On<FiscalRequest, FiscalResult>(
            AgentMethods.FiscalReturn, req => _ops.FiscalAsync(req, isReturn: true, CancellationToken.None));
        connection.On<FiscalMoneyRequest, FiscalShiftResult>(
            AgentMethods.FiscalMoney, req => _ops.FiscalMoneyAsync(req, CancellationToken.None));
        connection.On(AgentMethods.FiscalZReport, () => _ops.FiscalZReportAsync(CancellationToken.None));
        connection.On<PrintReportRequest, PrintResult>(AgentMethods.PrintReport, req => _ops.PrintReport(req));
    }

    private async Task SendHelloAsync(HubConnection connection, CancellationToken ct)
    {
        try
        {
            await connection.InvokeAsync("Hello", _ops.Hello(), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Hello failed: {Error}", ex.Message);
        }
    }

    private sealed class ForeverRetryPolicy : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) =>
            TimeSpan.FromSeconds(Math.Min(30, 2 + retryContext.PreviousRetryCount * 3));
    }
}
