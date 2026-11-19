using System.Net.Http.Json;
using MarketPos.BackOffice.Options;
using Microsoft.Extensions.Options;

namespace MarketPos.BackOffice.Services;

public sealed class LocalAgentClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly BackOfficeOptions _options;

    public LocalAgentClient(IHttpClientFactory httpClientFactory, IOptions<BackOfficeOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public string BaseUrl => string.IsNullOrWhiteSpace(_options.LocalAgentBaseUrl)
        ? "http://127.0.0.1:5179"
        : _options.LocalAgentBaseUrl.TrimEnd('/');

    public async Task<LocalAgentHealth?> GetHealthAsync(CancellationToken ct)
    {
        HttpClient client = CreateClient();
        using HttpResponseMessage response = await client.GetAsync("health", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<LocalAgentHealth>(cancellationToken: ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken ct)
    {
        HttpClient client = CreateClient();
        using HttpResponseMessage response = await client.GetAsync("printers", ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        PrintersPayload? payload = await response.Content
            .ReadFromJsonAsync<PrintersPayload>(cancellationToken: ct)
            .ConfigureAwait(false);
        return (IReadOnlyList<string>?)payload?.Printers ?? Array.Empty<string>();
    }

    public async Task<(bool Ok, string Message)> PrintTextAsync(string printerName, string? text, CancellationToken ct)
    {
        HttpClient client = CreateClient();
        using HttpResponseMessage response = await client
            .PostAsJsonAsync("print/text", new { printerName, text }, ct)
            .ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode
            ? (true, body)
            : (false, $"{(int)response.StatusCode}: {body}");
    }

    public async Task<TerminalPingResult?> PingTerminalAsync(string host, int port, CancellationToken ct)
    {
        HttpClient client = CreateClient();
        using HttpResponseMessage response = await client
            .PostAsJsonAsync("terminal/ping", new { host, port }, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TerminalPingResult>(cancellationToken: ct)
            .ConfigureAwait(false);
    }

    private HttpClient CreateClient()
    {
        HttpClient client = _httpClientFactory.CreateClient("local-agent");
        client.BaseAddress = new Uri(BaseUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromSeconds(10);
        return client;
    }

    private sealed class PrintersPayload
    {
        public List<string>? Printers { get; set; }
    }
}

public sealed class LocalAgentHealth
{
    public string? Status { get; set; }
    public string? Service { get; set; }
    public string? Machine { get; set; }
    public DateTime? Utc { get; set; }
}

public sealed class TerminalPingResult
{
    public bool Ok { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; }
    public string? Message { get; set; }
}
