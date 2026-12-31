using System.Drawing.Printing;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MarketPos.LocalAgent.Hub;
using MarketPos.LocalAgent.Printing;
using Microsoft.Extensions.Options;

namespace MarketPos.LocalAgent;

/// <summary>Hardware operations shared by the SignalR client and the localhost diagnostics API.</summary>
internal sealed class AgentOperations
{
    private readonly LocalAgentOptions _opts;
    private readonly ReceiptFormatter _formatter;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IHostEnvironment _env;
    private readonly ILogger<AgentOperations> _logger;

    // One card operation at a time: a terminal cannot serve two charges.
    private readonly SemaphoreSlim _terminalLock = new(1, 1);

    public AgentOperations(
        IOptions<LocalAgentOptions> options,
        IHttpClientFactory httpFactory,
        IHostEnvironment env,
        ILogger<AgentOperations> logger)
    {
        _opts = options.Value;
        _formatter = new ReceiptFormatter(_opts.Printing);
        _httpFactory = httpFactory;
        _env = env;
        _logger = logger;
    }

    public AgentHello Hello() => new(
        Environment.MachineName,
        typeof(AgentOperations).Assembly.GetName().Version?.ToString() ?? "0",
        _opts.DefaultPrinter,
        TerminalEndpoint,
        _opts.Webkassa.Enabled);

    public AgentHealth Health() => new(
        "ok",
        Environment.MachineName,
        DateTime.UtcNow,
        string.IsNullOrWhiteSpace(_opts.DefaultPrinter) ? null : _opts.DefaultPrinter,
        TerminalEndpoint,
        _opts.Webkassa.Enabled ? "webkassa" : "disabled");

    public AgentPrinters Printers()
    {
        List<string> names = new();
        foreach (string name in PrinterSettings.InstalledPrinters)
        {
            names.Add(name);
        }

        return new AgentPrinters(names, _opts.DefaultPrinter);
    }

    public PrintResult PrintText(PrintTextRequest body)
    {
        string text = string.IsNullOrEmpty(body.Text)
            ? $"MarketPos LocalAgent — тест печати\nКириллица: Ёё Щщ Ъъ, қазақша: Әә Ққ Өө\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}"
            : body.Text;
        return Send(body.PrinterName, () => _formatter.FormatText(text));
    }

    public PrintResult PrintReceipt(PrintReceiptRequest body)
    {
        if (body.Receipt == null || body.Receipt.Lines == null || body.Receipt.Lines.Count == 0)
        {
            return new PrintResult(false, "Receipt is empty.", null);
        }

        return Send(body.PrinterName, () => _formatter.FormatReceipt(body.Receipt));
    }

    public PrintResult PrintReport(PrintReportRequest body)
    {
        if (body.Report == null || body.Report.Rows == null || body.Report.Rows.Count == 0)
        {
            return new PrintResult(false, "Report is empty.", null);
        }

        return Send(body.PrinterName, () => _formatter.FormatReport(body.Report));
    }

    public static ReceiptDocument SampleReceipt() => new(
        "ТОО «Пример» — Магазин №1",
        "г. Алматы, ул. Абая 1",
        "WEB-20260101-120000-ABC123",
        DateTime.Now,
        false,
        null,
        new List<ReceiptLine>
        {
            new("Кофе американо", 2, 700m, 1400m),
            new("Құрт қазақша (тест длинного названия товара в две строки)", 1, 1250.5m, 1250.5m)
        },
        2650.5m,
        "Карта",
        "SIM-0001",
        "123456789",
        "https://consumer.oofd.kz?i=123456789",
        null,
        "Айгерім Сейітқызы");

    /// <summary>Sample receipt in text mode, decoded back from the printer code page (shows '?' for lost chars).</summary>
    public static ReportDocument SampleReport() => new(
        "ТОО «Пример» — Магазин №1",
        null,
        "Z-ОТЧЁТ (закрытие смены)",
        new List<ReportRow>
        {
            new("pair", "Касса", "Веб-касса Касса-1", false),
            new("pair", "Смена №", "12", false),
            new("pair", "Открыта", "29.12.2026 09:00", false),
            new("pair", "Закрыта", "29.12.2026 21:05", false),
            new("pair", "Кассир", "Айгерім Сейітқызы", false),
            new("line", null, null, false),
            new("pair", "Продажи (148)", "1 254 300.50", false),
            new("pair", "Возвраты (2)", "3 400.00", false),
            new("pair", "Выручка", "1 250 900.50", true),
            new("line", null, null, false),
            new("text", "По способам оплаты:", null, false),
            new("pair", " Наличные", "450 900.50", false),
            new("pair", " Карта", "800 000.00", false),
            new("pair", "   продажи / возвраты", "803 400.00 / 3 400.00", false),
            new("line", null, null, false),
            new("pair", " Ожидается", "455 900.50", true),
            new("pair", " Пересчитано", "455 800.50", false),
            new("pair", " Недостача", "100.00", true),
            new("dline", null, null, false)
        },
        "Смена закрыта");

    public string PreviewSample(bool report = false)
    {
        PrintingOptions textOpts = new()
        {
            Mode = "text",
            CodePage = _opts.Printing.CodePage,
            Width = _opts.Printing.Width,
            FeedLines = 0,
            PrintQr = true
        };
        ReceiptFormatter f = new(textOpts);
        byte[] bytes = report ? f.FormatReport(SampleReport()) : f.FormatReceipt(SampleReceipt());
        return Encoding.GetEncoding(textOpts.CodePage <= 0 ? 866 : textOpts.CodePage).GetString(bytes);
    }

    private PrintResult Send(string? requestedPrinter, Func<byte[]> render)
    {
        string? printer = ResolvePrinter(requestedPrinter);
        if (printer == null)
        {
            return new PrintResult(false, "No printer configured or installed.", null);
        }

        byte[] data;
        try
        {
            data = render();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Receipt formatting failed");
            return new PrintResult(false, "Formatting failed: " + ex.Message, printer);
        }

        bool ok = RawPrinterHelper.SendBytes(printer, data);
        return ok
            ? new PrintResult(true, "sent", printer)
            : new PrintResult(false, $"Failed to send to printer '{printer}'.", printer);
    }

    /// <summary>Only installed printers are accepted — the server cannot name arbitrary devices.</summary>
    private string? ResolvePrinter(string? requested)
    {
        List<string> installed = new();
        foreach (string name in PrinterSettings.InstalledPrinters)
        {
            installed.Add(name);
        }

        foreach (string? candidate in new[] { requested?.Trim(), _opts.DefaultPrinter })
        {
            if (!string.IsNullOrWhiteSpace(candidate) &&
                installed.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return installed.FirstOrDefault();
    }

    /// <summary>TCP check of the configured terminal only (no arbitrary hosts — not a port scanner).</summary>
    public async Task<TerminalPingResult> PingTerminalAsync(CancellationToken ct)
    {
        string host = _opts.TerminalHost;
        int port = _opts.TerminalPort;
        if (string.IsNullOrWhiteSpace(host) || port <= 0)
        {
            return new TerminalPingResult(false, host, port, "Terminal host/port not configured.");
        }

        try
        {
            using TcpClient client = new();
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(host, port, linked.Token).ConfigureAwait(false);
            return new TerminalPingResult(true, host, port, "TCP connect ok");
        }
        catch (Exception ex)
        {
            return new TerminalPingResult(false, host, port, ex.Message);
        }
    }

    /// <summary>
    /// MVP line protocol: sends <c>CHARGE|amount|currency|reference</c>, expects <c>OK|rrn</c>.
    /// Anything else (including no answer) is a decline. Replace with the bank's protocol.
    /// </summary>
    public async Task<TerminalChargeResult> ChargeAsync(TerminalChargeRequest body, CancellationToken ct)
    {
        if (body.Amount <= 0)
        {
            return new TerminalChargeResult(false, "Amount must be > 0.", null, body.Amount, false);
        }

        string currency = string.IsNullOrWhiteSpace(body.Currency) ? "KZT" : body.Currency;
        await _terminalLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string response = await SendTerminalLineAsync(
                    $"CHARGE|{body.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}|{currency}|{body.Reference}",
                    ct)
                .ConfigureAwait(false);
            if (TryParseOk(response, out string? rrn))
            {
                return new TerminalChargeResult(true, "approved", rrn, body.Amount, false);
            }

            return new TerminalChargeResult(false, string.IsNullOrWhiteSpace(response) ? "Нет ответа терминала" : response, null, body.Amount, false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
        {
            if (_opts.SimulateTerminalSuccess && _env.IsDevelopment())
            {
                _logger.LogWarning("Terminal unreachable, SIMULATED approval (Development only): {Error}", ex.Message);
                return new TerminalChargeResult(true, "SIMULATED (dev): " + ex.Message, $"SIM-{DateTime.UtcNow:yyyyMMddHHmmss}", body.Amount, true);
            }

            return new TerminalChargeResult(false, ex.Message, null, body.Amount, false);
        }
        finally
        {
            _terminalLock.Release();
        }
    }

    /// <summary>Reversal of an approved charge (sale failed to save on the server).</summary>
    public async Task<TerminalCancelResult> CancelAsync(TerminalCancelRequest body, CancellationToken ct)
    {
        if (body.Rrn.StartsWith("SIM-", StringComparison.Ordinal))
        {
            return new TerminalCancelResult(true, "simulated charge — nothing to cancel");
        }

        await _terminalLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string response = await SendTerminalLineAsync(
                    $"CANCEL|{body.Rrn}|{body.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}|{body.Currency}",
                    ct)
                .ConfigureAwait(false);
            return TryParseOk(response, out _)
                ? new TerminalCancelResult(true, "cancelled")
                : new TerminalCancelResult(false, string.IsNullOrWhiteSpace(response) ? "Нет ответа терминала" : response);
        }
        catch (Exception ex)
        {
            return new TerminalCancelResult(false, ex.Message);
        }
        finally
        {
            _terminalLock.Release();
        }
    }

    /// <summary>
    /// Refund of an earlier card payment (any amount up to the original). MVP line protocol:
    /// <c>REFUND|amount|currency|originalRrn|reference</c>, expects <c>OK|rrn</c>.
    /// Never simulated as a success when the terminal is unreachable — money must not be assumed returned.
    /// </summary>
    public async Task<TerminalChargeResult> RefundAsync(TerminalRefundRequest body, CancellationToken ct)
    {
        if (body.Amount <= 0)
        {
            return new TerminalChargeResult(false, "Amount must be > 0.", null, body.Amount, false);
        }

        if (body.OriginalRrn?.StartsWith("SIM-", StringComparison.Ordinal) == true && _env.IsDevelopment())
        {
            return new TerminalChargeResult(true, "simulated charge — simulated refund", $"SIM-R-{DateTime.UtcNow:yyyyMMddHHmmss}", body.Amount, true);
        }

        string currency = string.IsNullOrWhiteSpace(body.Currency) ? "KZT" : body.Currency;
        await _terminalLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string response = await SendTerminalLineAsync(
                    $"REFUND|{body.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}|{currency}|{body.OriginalRrn}|{body.Reference}",
                    ct)
                .ConfigureAwait(false);
            return TryParseOk(response, out string? rrn)
                ? new TerminalChargeResult(true, "refunded", rrn, body.Amount, false)
                : new TerminalChargeResult(false, string.IsNullOrWhiteSpace(response) ? "Нет ответа терминала" : response, null, body.Amount, false);
        }
        catch (Exception ex)
        {
            return new TerminalChargeResult(false, ex.Message, null, body.Amount, false);
        }
        finally
        {
            _terminalLock.Release();
        }
    }

    public async Task<FiscalResult> FiscalAsync(FiscalRequest body, bool isReturn, CancellationToken ct)
    {
        if (!_opts.Webkassa.Enabled)
        {
            // No fake fiscal numbers: the caller must see the receipt was NOT registered.
            return new FiscalResult(true, true, "ОФД отключён в настройках агента — чек не фискализирован.", null, null);
        }

        if (body.Lines == null || body.Lines.Count == 0)
        {
            return new FiscalResult(false, false, "Receipt has no lines.", null, null);
        }

        bool mixed = string.Equals(body.PaymentType, "mixed", StringComparison.OrdinalIgnoreCase);
        decimal byCard = mixed ? body.CardAmount ?? 0m
            : string.Equals(body.PaymentType, "card", StringComparison.OrdinalIgnoreCase) ? body.Total
            : 0m;
        if (mixed && (byCard <= 0 || byCard >= body.Total))
        {
            return new FiscalResult(false, false, "Mixed payment without a valid card amount.", null, null);
        }

        try
        {
            (WebkassaSession? wk, string? error) = await OpenWebkassaAsync(ct).ConfigureAwait(false);
            if (wk == null)
            {
                return new FiscalResult(false, false, error, null, null);
            }

            // Webkassa OperationType: 2 = продажа, 3 = возврат продажи. PaymentType: 0 = наличные, 1 = карта, each at most once.
            // Webkassa takes the cash received from the buyer; Change = received - cash due.
            decimal cashDue = body.Total - byCard;
            decimal cash = !isReturn && cashDue > 0 && body.Received > cashDue ? body.Received.Value : cashDue;
            var check = new
            {
                Token = wk.Token,
                CashboxUniqueNumber = wk.Cashbox,
                OperationType = isReturn ? 3 : 2,
                ExternalCheckNumber = body.DocumentNumber,
                Positions = body.Lines.Select(l => new
                {
                    Count = l.Quantity,
                    Price = l.Price,
                    // Rounding of partial returns: keep the position sum equal to what is paid.
                    Discount = Math.Max(0m, LineRounding(l)),
                    Markup = Math.Max(0m, -LineRounding(l)),
                    PositionType = 0,
                    Tax = l.VatPercent > 0 ? Math.Round(l.Total * l.VatPercent / (100m + l.VatPercent), 2) : 0m,
                    TaxType = l.VatPercent > 0 ? 100 : 0,
                    TaxPercent = l.VatPercent,
                    PositionName = string.IsNullOrWhiteSpace(l.Name) ? "Товар" : l.Name,
                    UnitCode = l.UnitCode > 0 ? l.UnitCode : 796
                }).ToArray(),
                Payments = new[] { new { Sum = cash, PaymentType = 0 }, new { Sum = byCard, PaymentType = 1 } }
                    .Where(p => p.Sum > 0 || (body.Total == 0 && p.PaymentType == 0))
                    .ToArray(),
                Change = cash - cashDue,
                // 0 = positions and total to 2 decimals (2 would round every position to whole tenge).
                RoundType = 0,
                ReturnBasisDetails = isReturn && body.Basis is FiscalReturnBasis basis
                    ? new
                    {
                        DateTime = basis.Date.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                        Total = basis.Total,
                        CheckNumber = basis.CheckNumber,
                        RegistrationNumber = basis.RegistrationNumber,
                        IsOffline = basis.Offline
                    }
                    : null
            };

            string checkBody = await PostJsonAsync(wk.Client, wk.BaseUrl + "/api/v4/check", check, ct).ConfigureAwait(false);
            // A repeated ExternalCheckNumber answers error 14 together with Data of the receipt registered earlier,
            // so a resend after a lost answer lands here with the original number and is a success.
            string? checkNumber = ReadData(checkBody, "CheckNumber");
            if (string.IsNullOrWhiteSpace(checkNumber))
            {
                return new FiscalResult(false, false, "Webkassa: " + ErrorText(checkBody), null, null);
            }

            return new FiscalResult(
                true,
                false,
                "webkassa ok",
                checkNumber,
                ReadData(checkBody, "TicketUrl"),
                ReadData(checkBody, "Cashbox", "RegistrationNumber"),
                DateTime.TryParseExact(ReadData(checkBody, "DateTime"), "dd.MM.yyyy HH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime at) ? at : null,
                string.Equals(ReadData(checkBody, "OfflineMode"), "true", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Webkassa call failed");
            return new FiscalResult(false, false, NetworkErrorText(ex), null, null);
        }
    }

    private static decimal LineRounding(FiscalLine l) =>
        Math.Round(l.Price * l.Quantity, 2, MidpointRounding.AwayFromZero) - l.Total;

    /// <summary>Cash deposit / withdrawal in the OFD shift (Webkassa MoneyOperation: 0 = внесение, 1 = изъятие).</summary>
    public Task<FiscalShiftResult> FiscalMoneyAsync(FiscalMoneyRequest body, CancellationToken ct)
    {
        if (body.Amount <= 0)
        {
            return Task.FromResult(new FiscalShiftResult(false, false, "Amount must be positive.", null));
        }

        return WebkassaShiftCallAsync("/api/v4/MoneyOperation", token => new
        {
            Token = token,
            CashboxUniqueNumber = _opts.Webkassa.CashboxUniqueNumber,
            OperationType = body.Deposit ? 0 : 1,
            Sum = body.Amount,
            ExternalCheckNumber = body.Reference
        }, ct);
    }

    /// <summary>Closes the OFD shift (Webkassa ZReport).</summary>
    public Task<FiscalShiftResult> FiscalZReportAsync(CancellationToken ct) =>
        WebkassaShiftCallAsync("/api/v4/ZReport", token => new
        {
            Token = token,
            CashboxUniqueNumber = _opts.Webkassa.CashboxUniqueNumber
        }, ct);

    private async Task<FiscalShiftResult> WebkassaShiftCallAsync(string path, Func<string, object> payload, CancellationToken ct)
    {
        if (!_opts.Webkassa.Enabled)
        {
            return new FiscalShiftResult(true, true, "ОФД отключён в настройках агента.", null);
        }

        try
        {
            (WebkassaSession? wk, string? error) = await OpenWebkassaAsync(ct).ConfigureAwait(false);
            if (wk == null)
            {
                return new FiscalShiftResult(false, false, error, null);
            }

            string body = await PostJsonAsync(wk.Client, wk.BaseUrl + path, payload(wk.Token), ct).ConfigureAwait(false);
            if (!HasData(body))
            {
                return new FiscalShiftResult(false, false, "Webkassa: " + ErrorText(body), null);
            }

            return new FiscalShiftResult(true, false, "webkassa ok", ReadData(body, "ShiftNumber"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Webkassa {Path} failed", path);
            return new FiscalShiftResult(false, false, NetworkErrorText(ex), null);
        }
    }

    private sealed record WebkassaSession(HttpClient Client, string BaseUrl, string Token, string Cashbox);

    private async Task<(WebkassaSession? Session, string? Error)> OpenWebkassaAsync(CancellationToken ct)
    {
        WebkassaOptions wk = _opts.Webkassa;
        if (string.IsNullOrWhiteSpace(wk.ApiUrl) || string.IsNullOrWhiteSpace(wk.ApiKey) || string.IsNullOrWhiteSpace(wk.Login) ||
            string.IsNullOrWhiteSpace(wk.Password) || string.IsNullOrWhiteSpace(wk.CashboxUniqueNumber))
        {
            return (null, "Webkassa не настроена: нужны ApiUrl, ApiKey, Login, Password, CashboxUniqueNumber.");
        }

        HttpClient client = _httpFactory.CreateClient("webkassa");
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.Add("x-api-key", wk.ApiKey.Trim());
        string baseUrl = wk.ApiUrl.TrimEnd('/');

        string authBody = await PostJsonAsync(client, baseUrl + "/api/v4/Authorize", new { Login = wk.Login, Password = wk.Password }, ct)
            .ConfigureAwait(false);
        string? token = ReadData(authBody, "Token");
        return string.IsNullOrWhiteSpace(token)
            ? (null, "Webkassa, вход: " + ErrorText(authBody))
            : (new WebkassaSession(client, baseUrl, token, wk.CashboxUniqueNumber), null);
    }

    private static string NetworkErrorText(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or IOException ? "Webkassa не отвечает." : ex.Message;

    /// <summary>"Errors": [{ Code, Text }] as "text (код n)"; the raw body when it is something else (e.g. 401).</summary>
    private static string ErrorText(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("Errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array)
            {
                string text = string.Join("; ", errors.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.Object)
                    .Select(e => $"{(e.TryGetProperty("Text", out JsonElement t) ? t.ToString() : "ошибка")} (код {(e.TryGetProperty("Code", out JsonElement c) ? c.ToString() : "?")})"));
                if (text.Length > 0)
                {
                    return Trim(text);
                }
            }
        }
        catch (JsonException)
        {
        }

        return string.IsNullOrWhiteSpace(json) ? "пустой ответ" : Trim(json);
    }

    private static bool HasData(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("Data", out JsonElement data) &&
                   data.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private string? TerminalEndpoint =>
        string.IsNullOrWhiteSpace(_opts.TerminalHost) ? null : $"{_opts.TerminalHost}:{_opts.TerminalPort}";

    private async Task<string> SendTerminalLineAsync(string line, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_opts.TerminalHost) || _opts.TerminalPort <= 0)
        {
            throw new IOException("Terminal host/port not configured.");
        }

        using TcpClient client = new();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(_opts.TerminalTimeoutSeconds <= 0 ? 90 : _opts.TerminalTimeoutSeconds));
        await client.ConnectAsync(_opts.TerminalHost, _opts.TerminalPort, linked.Token).ConfigureAwait(false);
        await using NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"), linked.Token).ConfigureAwait(false);

        byte[] buf = new byte[512];
        int read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), linked.Token).ConfigureAwait(false);
        return read > 0 ? Encoding.ASCII.GetString(buf, 0, read).Trim() : string.Empty;
    }

    private static bool TryParseOk(string response, out string? rrn)
    {
        rrn = null;
        if (!response.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] parts = response.Split('|');
        rrn = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1])
            ? parts[1].Trim()
            : $"LA-{DateTime.UtcNow:yyyyMMddHHmmss}";
        return true;
    }

    private static async Task<string> PostJsonAsync(HttpClient client, string url, object payload, CancellationToken ct)
    {
        using StringContent content = new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using HttpResponseMessage res = await client.PostAsync(url, content, ct).ConfigureAwait(false);
        return await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Webkassa wraps results as { "Data": { ... }, "Errors": [...] }.</summary>
    private static string? ReadData(string json, params string[] path)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement value = doc.RootElement;
            foreach (string name in path.Prepend("Data"))
            {
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out value))
                {
                    return null;
                }
            }

            return value.ValueKind == JsonValueKind.Null ? null : value.ToString();
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string Trim(string s) => s.Length > 300 ? s[..300] : s;
}

internal sealed class LocalAgentOptions
{
    public const string SectionName = "LocalAgent";

    /// <summary>Diagnostics API; loopback only.</summary>
    public string ListenUrl { get; set; } = "http://127.0.0.1:5179";

    public string DefaultPrinter { get; set; } = string.Empty;
    public string TerminalHost { get; set; } = "127.0.0.1";
    public int TerminalPort { get; set; } = 8080;
    public int TerminalTimeoutSeconds { get; set; } = 90;

    /// <summary>Approve card payments when the terminal is unreachable. Honored only in Development.</summary>
    public bool SimulateTerminalSuccess { get; set; }

    public WebkassaOptions Webkassa { get; set; } = new();

    public PrintingOptions Printing { get; set; } = new();
}

internal sealed class WebkassaOptions
{
    public bool Enabled { get; set; }
    /// <summary>API v4 host: test https://devkkm.webkassa.kz, production — as given by Webkassa.</summary>
    public string ApiUrl { get; set; } = "https://devkkm.webkassa.kz";

    /// <summary>Integrator key, sent as the x-api-key header.</summary>
    public string ApiKey { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string CashboxUniqueNumber { get; set; } = string.Empty;
}

internal sealed class AgentServerOptions
{
    public const string SectionName = "Server";

    /// <summary>e.g. https://api.dominium.kz/office/hubs/agent</summary>
    public string HubUrl { get; set; } = string.Empty;

    /// <summary>Agent token from Office → Local Agent → «Создать токен».</summary>
    public string Token { get; set; } = string.Empty;
}
