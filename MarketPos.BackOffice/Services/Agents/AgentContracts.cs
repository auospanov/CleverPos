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

/// <param name="UnitCode">Unit of measure by the national classifier: 796 = piece, 166 = kg.</param>
public sealed record FiscalLine(string Name, decimal Quantity, decimal Price, decimal Total, decimal VatPercent, int UnitCode = 796);

/// <param name="PaymentType">"cash", "card" or "mixed" (part by card, the rest in cash).</param>
/// <param name="DocumentNumber">Also the OFD idempotency key (ExternalCheckNumber): resending it never registers a second receipt.</param>
/// <param name="Received">Cash handed over by the buyer when it is more than the cash due; the rest is the change.</param>
/// <param name="CardAmount">Mixed payment only: the sum by card.</param>
/// <param name="Basis">For returns: the registered sale receipt (required by cash register protocol 2.0.3+).</param>
public sealed record FiscalRequest(
    string DocumentNumber,
    string PaymentType,
    decimal Total,
    List<FiscalLine> Lines,
    FiscalReturnBasis? Basis = null,
    decimal? Received = null,
    decimal? CardAmount = null);

public sealed record FiscalReturnBasis(DateTime Date, decimal Total, string CheckNumber, string RegistrationNumber, bool Offline);

/// <param name="Skipped">Fiscalization is disabled on the agent — no receipt was registered.</param>
/// <param name="RegistrationNumber">Cash register number at the tax office; needed later to return this receipt.</param>
/// <param name="CheckDate">Registration time reported by the OFD (local).</param>
/// <param name="Offline">The OFD service issued the receipt in autonomous mode.</param>
public sealed record FiscalResult(
    bool Ok,
    bool Skipped,
    string? Message,
    string? FiscalNumber,
    string? QrUrl,
    string? RegistrationNumber = null,
    DateTime? CheckDate = null,
    bool Offline = false);

/// <summary>Refund (part of) an earlier card payment — a new operation, unlike a same-day cancel.</summary>
public sealed record TerminalRefundRequest(decimal Amount, string Currency, string? OriginalRrn, string? Reference);

/// <param name="Unit">Printed after the quantity of weighed goods (кг).</param>
/// <param name="Total">Paid for the line, after the discount.</param>
/// <param name="Discount">Taken off price × quantity, with the line's share of a receipt discount.</param>
public sealed record ReceiptLine(string Name, decimal Quantity, decimal Price, decimal Total, string? Unit = null, decimal Discount = 0);

/// <summary>Receipt content; the agent lays it out for the printer (width, code page, QR).</summary>
/// <param name="FiscalNote">Shown when the receipt was not registered with the OFD.</param>
/// <param name="Cashier">Cashier name printed on the receipt.</param>
/// <param name="Received">Cash handed over, when there was change.</param>
/// <param name="CardAmount">Mixed payment only: the sum by card; PaymentLabel and Received are then about the cash part.</param>
/// <param name="IsCopy">Reprint: the receipt is marked «КОПИЯ».</param>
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
    string? Cashier = null,
    bool IsCopy = false,
    decimal? Received = null,
    decimal? CardAmount = null);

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
