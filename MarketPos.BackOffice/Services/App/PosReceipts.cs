using MarketPos.BackOffice.Services.Agents;

namespace MarketPos.BackOffice.Services.App;

/// <summary>What the POS does with a saved sale or return: OFD first, then print with the fiscal number.</summary>
public static class PosReceipts
{
    /// <summary>The document is already saved, so every failure here is only a warning for the cashier.</summary>
    public static async Task<(FiscalResult Fiscal, List<string> Warnings)> FiscalizeAndPrintAsync(
        IFiscalReceiptService fiscal,
        LocalAgentClient agent,
        Guid documentOid,
        string company,
        CancellationToken ct)
    {
        List<string> warnings = new();
        FiscalResult result = await fiscal.SendAsync(documentOid, ct);
        if (result.Skipped)
        {
            warnings.Add($"Чек НЕ фискализирован: {result.Message}");
        }
        else if (!result.Ok)
        {
            warnings.Add($"Чек пока НЕ в ОФД: {result.Message} Отправка повторится автоматически.");
        }

        if (await PrintAsync(fiscal, agent, documentOid, company, copy: false, ct) is string problem)
        {
            warnings.Add(problem);
        }

        return (result, warnings);
    }

    /// <summary>Returns the problem, or null when printed.</summary>
    public static async Task<string?> PrintAsync(
        IFiscalReceiptService fiscal,
        LocalAgentClient agent,
        Guid documentOid,
        string company,
        bool copy,
        CancellationToken ct)
    {
        if (!agent.IsOnline)
        {
            return "Чек не напечатан: агент не подключён.";
        }

        ReceiptDocument? receipt = fiscal.BuildReceipt(documentOid, company, copy);
        if (receipt == null)
        {
            return "Документ не найден.";
        }

        PrintResult print = await agent.PrintReceiptAsync(receipt, ct);
        return print.Ok ? null : "Печать: " + print.Message;
    }

    public static string? FiscalNumberOf(FiscalResult? f) =>
        f is { Ok: true, Skipped: false } && !string.IsNullOrWhiteSpace(f.FiscalNumber) ? f.FiscalNumber : null;
}
