namespace MarketPos.LocalAgent.Hub;

// Wire contracts between BackOffice (hub) and MarketPos.LocalAgent (SignalR client).
// Keep in sync with MarketPos.BackOffice/Services/Agents/AgentContracts.cs — JSON shape (camelCase) must match.

/// <summary>Hub → agent method names.</summary>
public static class AgentMethods
{
    public const string Health = "Health";
    public const string Printers = "Printers";
    public const string PrintText = "PrintText";
    public const string TerminalPing = "TerminalPing";
    public const string TerminalCharge = "TerminalCharge";
    public const string TerminalCancel = "TerminalCancel";
    public const string FiscalSale = "FiscalSale";
    public const string FiscalReturn = "FiscalReturn";
}

public sealed record AgentHello(string Machine, string Version, string? DefaultPrinter, string? Terminal, bool FiscalEnabled);

public sealed record AgentHealth(string Status, string Machine, DateTime Utc, string? Printer, string? Terminal, string Fiscal);

public sealed record AgentPrinters(List<string> Printers, string? DefaultPrinter);

public sealed record PrintTextRequest(string? PrinterName, string? Text);

public sealed record PrintResult(bool Ok, string Message, string? Printer);

public sealed record TerminalPingResult(bool Ok, string? Host, int Port, string? Message);

public sealed record TerminalChargeRequest(decimal Amount, string Currency, string? Reference);

public sealed record TerminalChargeResult(bool Ok, string? Message, string? Rrn, decimal Amount, bool Simulated);

public sealed record TerminalCancelRequest(string Rrn, decimal Amount, string Currency);

public sealed record TerminalCancelResult(bool Ok, string? Message);

public sealed record FiscalLine(string Name, decimal Quantity, decimal Price, decimal Total, decimal VatPercent);

/// <param name="PaymentType">"cash" or "card".</param>
public sealed record FiscalRequest(string DocumentNumber, string PaymentType, decimal Total, List<FiscalLine> Lines);

/// <param name="Skipped">Fiscalization is disabled on the agent — no receipt was registered.</param>
public sealed record FiscalResult(bool Ok, bool Skipped, string? Message, string? FiscalNumber, string? QrUrl);
