namespace MarketPos.BackOffice.Services.Agents;

// Wire contracts between BackOffice (hub) and MarketPos.LocalAgent (SignalR client).
// Keep in sync with MarketPos.LocalAgent/Hub/AgentContracts.cs — JSON shape (camelCase) must match.

/// <summary>Hub → agent method names.</summary>
public static class AgentMethods
{
    public const string Health = "Health";
    public const string Printers = "Printers";
    public const string PrintText = "PrintText";
    public const string TerminalPing = "TerminalPing";
    public const string TerminalCharge = "TerminalCharge";
    public const string TerminalCancel = "TerminalCancel";
    public const string TerminalRefund = "TerminalRefund";
    public const string PrintReceipt = "PrintReceipt";
    public const string FiscalSale = "FiscalSale";
    public const string FiscalReturn = "FiscalReturn";
    public const string FiscalMoney = "FiscalMoney";
    public const string FiscalZReport = "FiscalZReport";
    public const string PrintReport = "PrintReport";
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

/// <summary>Refund (part of) an earlier card payment — a new operation, unlike a same-day cancel.</summary>
public sealed record TerminalRefundRequest(decimal Amount, string Currency, string? OriginalRrn, string? Reference);

public sealed record ReceiptLine(string Name, decimal Quantity, decimal Price, decimal Total);

/// <summary>Receipt content; the agent lays it out for the printer (width, code page, QR).</summary>
/// <param name="FiscalNote">Shown when the receipt was not registered with the OFD.</param>
/// <param name="Cashier">Cashier name printed on the receipt.</param>
public sealed record ReceiptDocument(
    string Title,
    string? Subtitle,
    string DocumentNumber,
    DateTime Date,
    bool IsReturn,
    string? ParentDocumentNumber,
    List<ReceiptLine> Lines,
    decimal Total,
    string PaymentLabel,
    string? Rrn,
    string? FiscalNumber,
    string? FiscalQrUrl,
    string? FiscalNote,
    string? Cashier = null);

public sealed record PrintReceiptRequest(string? PrinterName, ReceiptDocument Receipt);

/// <summary>Cash deposit (внесение) or withdrawal (изъятие) registered with the OFD.</summary>
public sealed record FiscalMoneyRequest(decimal Amount, bool Deposit, string Reference);

/// <param name="ShiftNumber">OFD shift number, when the OFD returns one.</param>
public sealed record FiscalShiftResult(bool Ok, bool Skipped, string? Message, string? ShiftNumber);

/// <summary>One report line. Kind: "pair" (label … value), "text", "line" (---), "dline" (===), "blank".</summary>
public sealed record ReportRow(string Kind, string? Label, string? Value, bool Bold);

/// <summary>Non-sale slip (X/Z report, cash in/out); the agent lays it out like a receipt.</summary>
public sealed record ReportDocument(string Title, string? Subtitle, string Heading, List<ReportRow> Rows, string? Footer);

public sealed record PrintReportRequest(string? PrinterName, ReportDocument Report);
