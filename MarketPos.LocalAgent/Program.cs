using System.Net;
using MarketPos.LocalAgent;
using MarketPos.LocalAgent.Hub;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<LocalAgentOptions>(builder.Configuration.GetSection(LocalAgentOptions.SectionName));
builder.Services.Configure<AgentServerOptions>(builder.Configuration.GetSection(AgentServerOptions.SectionName));
builder.Services.AddHttpClient("webkassa");
builder.Services.AddSingleton<AgentOperations>();
builder.Services.AddHostedService<AgentHubConnection>();

// Diagnostics API is loopback-only. No CORS: web pages from other sites must not reach the till.
LocalAgentOptions listen = builder.Configuration.GetSection(LocalAgentOptions.SectionName).Get<LocalAgentOptions>() ?? new();
Uri listenUri = new(string.IsNullOrWhiteSpace(listen.ListenUrl) ? "http://127.0.0.1:5179" : listen.ListenUrl);
builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, listenUri.Port));

WebApplication app = builder.Build();

app.MapGet("/", () => Results.Redirect("/health"));

app.MapGet("/health", (AgentOperations ops) => Results.Ok(new
{
    agent = ops.Health(),
    server = AgentHubConnection.State.ToString()
}));

app.MapGet("/printers", (AgentOperations ops) => Results.Ok(ops.Printers()));

app.MapPost("/print/text", (PrintTextRequest body, AgentOperations ops) =>
{
    PrintResult r = ops.PrintText(body);
    return r.Ok ? Results.Ok(r) : Results.Problem(r.Message, statusCode: 500);
});

// Sample receipt with Cyrillic/Kazakh text, QR and cut — to tune Printing:CodePage/EscPosCodeTable/Width.
app.MapPost("/print/sample", (string? printer, AgentOperations ops) =>
{
    PrintResult r = ops.PrintReceipt(new PrintReceiptRequest(printer, AgentOperations.SampleReceipt()));
    return r.Ok ? Results.Ok(r) : Results.Problem(r.Message, statusCode: 500);
});

// Layout preview without a printer: the sample receipt as text, after code-page round trip.
app.MapGet("/print/preview", (string? kind, AgentOperations ops) =>
    Results.Text(ops.PreviewSample(report: string.Equals(kind, "report", StringComparison.OrdinalIgnoreCase)), "text/plain; charset=utf-8"));

app.MapPost("/terminal/ping", async (AgentOperations ops, CancellationToken ct) =>
    Results.Ok(await ops.PingTerminalAsync(ct).ConfigureAwait(false)));

// Card charge / cancel / fiscal are intentionally NOT exposed over HTTP:
// only the authenticated server connection (SignalR) may move money or register receipts.

app.Run();
