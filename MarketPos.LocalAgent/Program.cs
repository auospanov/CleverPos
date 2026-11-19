using System.Drawing.Printing;
using System.Net.Sockets;
using MarketPos.LocalAgent.Printing;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

WebApplication app = builder.Build();
app.UseCors();

app.MapGet("/", () => Results.Redirect("/health"));

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    service = "MarketPos.LocalAgent",
    machine = Environment.MachineName,
    utc = DateTime.UtcNow
}));

app.MapGet("/printers", () =>
{
    List<string> names = new();
    foreach (string name in PrinterSettings.InstalledPrinters)
    {
        names.Add(name);
    }

    return Results.Ok(new { printers = names, count = names.Count });
});

app.MapPost("/print/text", (PrintTextRequest body) =>
{
    if (string.IsNullOrWhiteSpace(body.PrinterName))
    {
        return Results.BadRequest(new { message = "PrinterName is required." });
    }

    string text = string.IsNullOrEmpty(body.Text)
        ? $"MarketPos LocalAgent test\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\n"
        : body.Text;

    // ESC/POS-ish cut footer optional; plain ASCII for smoke.
    bool ok = RawPrinterHelper.SendAscii(body.PrinterName.Trim(), text + "\n\n\n");
    return ok
        ? Results.Ok(new { message = "sent", printer = body.PrinterName })
        : Results.Problem($"Failed to send to printer '{body.PrinterName}'. Win32 error possible.", statusCode: 500);
});

app.MapPost("/terminal/ping", async (TerminalPingRequest body, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(body.Host))
    {
        return Results.BadRequest(new { message = "Host is required." });
    }

    int port = body.Port <= 0 ? 8080 : body.Port;
    try
    {
        using TcpClient client = new();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(body.TimeoutSeconds <= 0 ? 3 : body.TimeoutSeconds));
        await client.ConnectAsync(body.Host.Trim(), port, linked.Token).ConfigureAwait(false);
        return Results.Ok(new { ok = true, host = body.Host, port, message = "TCP connect ok" });
    }
    catch (Exception ex)
    {
        return Results.Ok(new { ok = false, host = body.Host, port, message = ex.Message });
    }
});

app.Run();

internal sealed record PrintTextRequest(string PrinterName, string? Text);
internal sealed record TerminalPingRequest(string Host, int Port = 8080, int TimeoutSeconds = 3);
