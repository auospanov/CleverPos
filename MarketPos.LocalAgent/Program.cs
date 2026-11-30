using System.Drawing.Printing;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MarketPos.LocalAgent.Printing;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<LocalAgentOptions>(builder.Configuration.GetSection(LocalAgentOptions.SectionName));
builder.Services.AddHttpClient("webkassa");
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

WebApplication app = builder.Build();
app.UseCors();

LocalAgentOptions agentOpts = app.Configuration.GetSection(LocalAgentOptions.SectionName).Get<LocalAgentOptions>()
    ?? new LocalAgentOptions();

app.MapGet("/", () => Results.Redirect("/health"));

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    service = "MarketPos.LocalAgent",
    machine = Environment.MachineName,
    utc = DateTime.UtcNow,
    printer = agentOpts.DefaultPrinter,
    terminal = $"{agentOpts.TerminalHost}:{agentOpts.TerminalPort}",
    fiscal = agentOpts.Webkassa.Enabled ? "webkassa" : "disabled"
}));

app.MapGet("/printers", () =>
{
    List<string> names = new();
    foreach (string name in PrinterSettings.InstalledPrinters)
    {
        names.Add(name);
    }

    return Results.Ok(new { printers = names, count = names.Count, defaultPrinter = agentOpts.DefaultPrinter });
});

app.MapPost("/print/text", (PrintTextRequest body) =>
{
    string printer = string.IsNullOrWhiteSpace(body.PrinterName)
        ? agentOpts.DefaultPrinter
        : body.PrinterName.Trim();
    if (string.IsNullOrWhiteSpace(printer))
    {
        // Fall back to first installed printer.
        foreach (string name in PrinterSettings.InstalledPrinters)
        {
            printer = name;
            break;
        }
    }

    if (string.IsNullOrWhiteSpace(printer))
    {
        return Results.BadRequest(new { message = "No printer configured or installed." });
    }

    string text = string.IsNullOrEmpty(body.Text)
        ? $"MarketPos LocalAgent test\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\n"
        : body.Text;

    bool ok = RawPrinterHelper.SendAscii(printer, text + "\n\n\n");
    return ok
        ? Results.Ok(new { message = "sent", printer })
        : Results.Problem($"Failed to send to printer '{printer}'.", statusCode: 500);
});

app.MapPost("/terminal/ping", async (TerminalPingRequest body, CancellationToken ct) =>
{
    string host = string.IsNullOrWhiteSpace(body.Host) ? agentOpts.TerminalHost : body.Host.Trim();
    int port = body.Port <= 0 ? agentOpts.TerminalPort : body.Port;
    if (string.IsNullOrWhiteSpace(host))
    {
        return Results.BadRequest(new { message = "Host is required." });
    }

    try
    {
        using TcpClient client = new();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(body.TimeoutSeconds <= 0 ? 3 : body.TimeoutSeconds));
        await client.ConnectAsync(host, port, linked.Token).ConfigureAwait(false);
        return Results.Ok(new { ok = true, host, port, message = "TCP connect ok" });
    }
    catch (Exception ex)
    {
        return Results.Ok(new { ok = false, host, port, message = ex.Message });
    }
});

app.MapPost("/terminal/charge", async (TerminalChargeRequest body, CancellationToken ct) =>
{
    string host = string.IsNullOrWhiteSpace(agentOpts.TerminalHost) ? "127.0.0.1" : agentOpts.TerminalHost;
    int port = agentOpts.TerminalPort <= 0 ? 8080 : agentOpts.TerminalPort;
    decimal amount = body.Amount;
    if (amount <= 0)
    {
        return Results.BadRequest(new { ok = false, message = "Amount must be > 0." });
    }

    // MVP: TCP connect + simple ASCII charge line. Real bank protocol plugged in later.
    try
    {
        using TcpClient client = new();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(agentOpts.TerminalTimeoutSeconds <= 0 ? 20 : agentOpts.TerminalTimeoutSeconds));
        await client.ConnectAsync(host, port, linked.Token).ConfigureAwait(false);
        await using NetworkStream stream = client.GetStream();
        string payload = $"CHARGE|{amount:0.00}|{(string.IsNullOrWhiteSpace(body.Currency) ? "KZT" : body.Currency)}\n";
        byte[] bytes = Encoding.ASCII.GetBytes(payload);
        await stream.WriteAsync(bytes, linked.Token).ConfigureAwait(false);

        byte[] buf = new byte[512];
        int read = 0;
        try
        {
            read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), linked.Token).ConfigureAwait(false);
        }
        catch
        {
            // Some terminals ACK by closing without body — treat connect+write as success in MVP.
        }

        string responseText = read > 0 ? Encoding.ASCII.GetString(buf, 0, read).Trim() : "NO_BODY";
        string rrn = $"LA-{DateTime.UtcNow:yyyyMMddHHmmss}";
        bool ok = !responseText.Contains("FAIL", StringComparison.OrdinalIgnoreCase)
                  && !responseText.Contains("DECLINE", StringComparison.OrdinalIgnoreCase);
        return Results.Ok(new
        {
            ok,
            message = ok ? "charge sent" : responseText,
            rrn,
            amount,
            terminalResponse = responseText
        });
    }
    catch (Exception ex)
    {
        // Dev-friendly: if terminal unreachable and SimulateTerminalSuccess=true, allow sale.
        if (agentOpts.SimulateTerminalSuccess)
        {
            return Results.Ok(new
            {
                ok = true,
                message = "simulated charge (terminal unreachable): " + ex.Message,
                rrn = $"SIM-{DateTime.UtcNow:yyyyMMddHHmmss}",
                amount
            });
        }

        return Results.Ok(new { ok = false, message = ex.Message, amount });
    }
});

app.MapPost("/fiscal/sale", async (FiscalRequest body, IHttpClientFactory httpFactory, CancellationToken ct) =>
{
    return await FiscalAsync(httpFactory, agentOpts, body, isReturn: false, ct).ConfigureAwait(false);
});

app.MapPost("/fiscal/return", async (FiscalRequest body, IHttpClientFactory httpFactory, CancellationToken ct) =>
{
    return await FiscalAsync(httpFactory, agentOpts, body, isReturn: true, ct).ConfigureAwait(false);
});

app.Run();

static async Task<IResult> FiscalAsync(
    IHttpClientFactory httpFactory,
    LocalAgentOptions opts,
    FiscalRequest body,
    bool isReturn,
    CancellationToken ct)
{
    if (!opts.Webkassa.Enabled)
    {
        string stub = $"WK-STUB-{(isReturn ? "R" : "S")}-{DateTime.UtcNow:yyyyMMddHHmmss}";
        return Results.Ok(new
        {
            ok = true,
            message = "Webkassa disabled — stub fiscal ticket.",
            fiscalNumber = stub,
            qrUrl = (string?)null
        });
    }

    if (string.IsNullOrWhiteSpace(opts.Webkassa.ApiUrl) ||
        string.IsNullOrWhiteSpace(opts.Webkassa.Login) ||
        string.IsNullOrWhiteSpace(opts.Webkassa.Password))
    {
        return Results.Ok(new { ok = false, message = "Webkassa credentials not configured." });
    }

    try
    {
        HttpClient client = httpFactory.CreateClient("webkassa");
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // Minimal Webkassa-style check payload (provider-specific fields may need tuning per account).
        var payload = new
        {
            Token = opts.Webkassa.Token,
            CashboxUniqueNumber = opts.Webkassa.CashboxUniqueNumber,
            OperationType = isReturn ? 1 : 0,
            ExternalCheckNumber = body.DocumentNumber,
            Positions = new[]
            {
                new
                {
                    Count = 1m,
                    Price = body.Total,
                    TaxPercent = 0,
                    TaxType = 0,
                    PositionName = string.IsNullOrWhiteSpace(body.ReceiptText) ? "Sale" : "Sale",
                    UnitCode = 796
                }
            },
            Payments = new[]
            {
                new { Sum = body.Total, PaymentType = 0 }
            }
        };

        using HttpRequestMessage authReq = new(HttpMethod.Post, opts.Webkassa.ApiUrl.TrimEnd('/') + "/api/Authorize");
        authReq.Content = new StringContent(JsonSerializer.Serialize(new
        {
            Login = opts.Webkassa.Login,
            Password = opts.Webkassa.Password
        }), Encoding.UTF8, "application/json");

        using HttpResponseMessage authRes = await client.SendAsync(authReq, ct).ConfigureAwait(false);
        string authBody = await authRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!authRes.IsSuccessStatusCode)
        {
            return Results.Ok(new { ok = false, message = "Webkassa auth failed: " + authBody });
        }

        string? token = opts.Webkassa.Token;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(authBody);
            if (doc.RootElement.TryGetProperty("Data", out JsonElement data) &&
                data.TryGetProperty("Token", out JsonElement tok))
            {
                token = tok.GetString();
            }
        }
        catch
        {
            // keep configured token
        }

        var checkPayload = new
        {
            Token = token,
            CashboxUniqueNumber = opts.Webkassa.CashboxUniqueNumber,
            OperationType = isReturn ? 1 : 0,
            ExternalCheckNumber = body.DocumentNumber,
            Positions = payload.Positions,
            Payments = payload.Payments
        };

        using HttpRequestMessage checkReq = new(HttpMethod.Post, opts.Webkassa.ApiUrl.TrimEnd('/') + "/api/Check");
        checkReq.Content = new StringContent(JsonSerializer.Serialize(checkPayload), Encoding.UTF8, "application/json");
        using HttpResponseMessage checkRes = await client.SendAsync(checkReq, ct).ConfigureAwait(false);
        string checkBody = await checkRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!checkRes.IsSuccessStatusCode)
        {
            return Results.Ok(new { ok = false, message = "Webkassa check failed: " + checkBody });
        }

        string fiscalNumber = body.DocumentNumber ?? Guid.NewGuid().ToString("N");
        string? qr = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(checkBody);
            if (doc.RootElement.TryGetProperty("Data", out JsonElement data))
            {
                if (data.TryGetProperty("CheckNumber", out JsonElement cn))
                {
                    fiscalNumber = cn.ToString();
                }

                if (data.TryGetProperty("TicketUrl", out JsonElement tu))
                {
                    qr = tu.GetString();
                }
            }
        }
        catch
        {
            // ignore parse
        }

        return Results.Ok(new { ok = true, message = "webkassa ok", fiscalNumber, qrUrl = qr });
    }
    catch (Exception ex)
    {
        return Results.Ok(new { ok = false, message = ex.Message });
    }
}

internal sealed class LocalAgentOptions
{
    public const string SectionName = "LocalAgent";
    public string DefaultPrinter { get; set; } = string.Empty;
    public string TerminalHost { get; set; } = "127.0.0.1";
    public int TerminalPort { get; set; } = 8080;
    public int TerminalTimeoutSeconds { get; set; } = 20;
    public bool SimulateTerminalSuccess { get; set; } = true;
    public WebkassaOptions Webkassa { get; set; } = new();
}

internal sealed class WebkassaOptions
{
    public bool Enabled { get; set; }
    public string ApiUrl { get; set; } = "https://devwkassa.webkassa.kz";
    public string Login { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string CashboxUniqueNumber { get; set; } = string.Empty;
}

internal sealed record PrintTextRequest(string? PrinterName, string? Text);
internal sealed record TerminalPingRequest(string? Host, int Port = 0, int TimeoutSeconds = 3);
internal sealed record TerminalChargeRequest(decimal Amount, string? Currency);
internal sealed record FiscalRequest(string? DocumentNumber, decimal Total, string? ReceiptText);
