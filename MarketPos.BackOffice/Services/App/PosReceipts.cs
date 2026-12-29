using MarketPos.BackOffice.Services.Agents;

namespace MarketPos.BackOffice.Services.App;

/// <summary>Builds what the agent prints and sends to the OFD for sales and returns.</summary>
public static class PosReceipts
{
    public static ReceiptDocument ForSale(string company, SaleQuote quote, SaleResult result, string? rrn, FiscalResult? fiscal, string? cashier = null) => new(
        company,
        quote.WarehouseName,
        result.DocumentNumber ?? string.Empty,
        result.Date,
        false,
        null,
        quote.Lines.Select(l => new ReceiptLine(l.Designation, l.Quantity, l.Price, l.Total)).ToList(),
        quote.Total,
        quote.IsCard ? "Карта" : "Наличные",
        rrn,
        FiscalNumber(fiscal),
        FiscalNumber(fiscal) != null ? fiscal!.QrUrl : null,
        FiscalNote(fiscal),
        cashier);

    public static ReceiptDocument ForReturn(string company, ReturnQuote quote, ReturnResult result, string? rrn, FiscalResult? fiscal, string? cashier = null) => new(
        company,
        null,
        result.DocumentNumber ?? string.Empty,
        result.Date,
        true,
        quote.Sale?.DocumentNumber,
        quote.Lines.Select(l => new ReceiptLine(l.Designation, l.Quantity, l.UnitPrice, l.Total)).ToList(),
        quote.Total,
        quote.Sale?.IsCard == true ? "Возврат на карту" : "Возврат наличными",
        rrn,
        FiscalNumber(fiscal),
        FiscalNumber(fiscal) != null ? fiscal!.QrUrl : null,
        FiscalNote(fiscal),
        cashier);

    public static FiscalRequest FiscalForSale(SaleQuote quote, SaleResult result) => new(
        result.DocumentNumber ?? string.Empty,
        quote.IsCard ? "card" : "cash",
        quote.Total,
        quote.Lines.Select(l => new FiscalLine(l.Designation, l.Quantity, l.Price, l.Total, 0m)).ToList());

    public static FiscalRequest FiscalForReturn(ReturnQuote quote, ReturnResult result) => new(
        result.DocumentNumber ?? string.Empty,
        quote.Sale?.IsCard == true ? "card" : "cash",
        quote.Total,
        quote.Lines.Select(l => new FiscalLine(l.Designation, l.Quantity, l.UnitPrice, l.Total, 0m)).ToList());

    /// <summary>
    /// After the document is saved: register with the OFD, keep its number on the document,
    /// then print (the receipt carries the fiscal number and QR). Returns warnings for the cashier.
    /// </summary>
    public static async Task<(FiscalResult Fiscal, List<string> Warnings)> FiscalizeAndPrintAsync(
        LocalAgentClient agent,
        FiscalRequest fiscalRequest,
        bool isReturn,
        Func<FiscalResult, ReceiptDocument> buildReceipt,
        Action<string> appendNote,
        CancellationToken ct)
    {
        List<string> warnings = new();
        FiscalResult fiscal = isReturn
            ? await agent.FiscalReturnAsync(fiscalRequest, ct)
            : await agent.FiscalSaleAsync(fiscalRequest, ct);
        if (FiscalNumber(fiscal) is string number)
        {
            appendNote($"ОФД {number}");
        }
        else
        {
            warnings.Add($"Чек НЕ фискализирован: {fiscal.Message}");
        }

        if (agent.IsOnline)
        {
            PrintResult print = await agent.PrintReceiptAsync(buildReceipt(fiscal), ct);
            if (!print.Ok)
            {
                warnings.Add("Печать: " + print.Message);
            }
        }
        else
        {
            warnings.Add("Чек не напечатан: агент не подключён.");
        }

        return (fiscal, warnings);
    }

    public static string? FiscalNumberOf(FiscalResult? f) => FiscalNumber(f);

    private static string? FiscalNumber(FiscalResult? f) =>
        f is { Ok: true, Skipped: false } && !string.IsNullOrWhiteSpace(f.FiscalNumber) ? f.FiscalNumber : null;

    private static string? FiscalNote(FiscalResult? f) =>
        FiscalNumber(f) != null ? null : "Чек не фискализирован";
}
