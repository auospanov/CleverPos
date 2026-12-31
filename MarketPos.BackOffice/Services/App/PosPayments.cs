using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

/// <summary>Part of a document paid one way; the amount is always positive. No method = cash (desktop default).</summary>
public sealed record PaymentPart(WebFinConfigurationPaymentMethod? Method, decimal Amount)
{
    public bool IsCard => PaymentTokens.IsCard(Method?.Token);
    public bool IsCash => PaymentTokens.IsCash(Method?.Token);
}

/// <summary>
/// How a document was paid. A LogicPOS document has one <c>PaymentMethod</c>, so a mixed payment (that field says cash)
/// is kept where the desktop reads its reports from: one FINANCE_DOCUMENT shift movement per method.
/// </summary>
public static class DocumentPayments
{
    /// <summary>One part, or for a mixed payment two or more, card first.</summary>
    public static IReadOnlyList<PaymentPart> Of(Session session, WebFinDocumentFinanceMaster doc) =>
        Of(session, new[] { doc })[doc.Oid];

    public static IReadOnlyDictionary<Guid, IReadOnlyList<PaymentPart>> Of(Session session, IReadOnlyCollection<WebFinDocumentFinanceMaster> docs)
    {
        Guid[] oids = docs.Select(d => d.Oid).ToArray();
        ILookup<Guid, WebPosWorkSessionMovement> movements = (oids.Length == 0
                ? new List<WebPosWorkSessionMovement>()
                : session.Query<WebPosWorkSessionMovement>()
                    .Where(m => m.DocumentFinanceMaster != null && oids.Contains(m.DocumentFinanceMaster.Oid) && !m.Disabled)
                    .ToList())
            .Where(m => ShiftLedger.TokenOf(m) == WebPosWorkSessionMovementType.FinanceDocument)
            .ToLookup(m => m.DocumentFinanceMaster!.Oid);
        return docs.ToDictionary(d => d.Oid, d => Split(d, movements[d.Oid]));
    }

    public static decimal CardAmount(IEnumerable<PaymentPart> parts) => parts.Where(p => p.IsCard).Sum(p => p.Amount);

    /// <summary>"Карта + Наличные".</summary>
    public static string Label(IEnumerable<PaymentPart> parts) =>
        string.Join(" + ", parts.Select(p => p.Method?.Designation ?? string.Empty).Where(s => s.Length > 0));

    private static IReadOnlyList<PaymentPart> Split(WebFinDocumentFinanceMaster doc, IEnumerable<WebPosWorkSessionMovement> movements)
    {
        List<PaymentPart> parts = movements
            .GroupBy(m => m.PaymentMethod?.Oid)
            .Select(g => new PaymentPart(g.First().PaymentMethod, Math.Round(Math.Abs(g.Sum(m => m.MovementAmount)), 2)))
            .Where(p => p.Amount > 0)
            .OrderByDescending(p => p.IsCard)
            .ToList();
        // Anything that does not add up is not a split we wrote: trust the document.
        return parts.Count > 1 && parts.Sum(p => p.Amount) == Math.Round(doc.TotalFinal, 2)
            ? parts
            : new[] { new PaymentPart(doc.PaymentMethod, doc.TotalFinal) };
    }
}

/// <summary>Part of a receipt by card, the rest in cash, from whichever sum the cashier typed.</summary>
/// <param name="Received">Cash handed over when it is more than the cash part.</param>
public sealed record MixedPayment(decimal Card, decimal Cash, decimal? Received, string? Problem)
{
    public decimal Change => Received is decimal r ? r - Cash : 0m;

    /// <param name="card">Sum for the card; null = whatever the cash does not cover.</param>
    /// <param name="received">Cash handed over; null = exactly what the card does not cover.</param>
    public static MixedPayment Resolve(decimal total, decimal? card, decimal? received)
    {
        if (card == null && received == null)
        {
            return Fail("Введите сумму по карте или сумму наличных.");
        }

        if (card == null && received >= total)
        {
            return Fail("Наличных хватает на весь чек — нажмите «Нал».");
        }

        decimal byCard = card ?? total - received!.Value;
        if (CheckCard(total, byCard) is string problem)
        {
            return Fail(problem);
        }

        decimal cash = total - byCard;
        if (received is decimal r && SaleQuote.CheckReceived(cash, r) is string cashProblem)
        {
            return Fail(cashProblem);
        }

        return new MixedPayment(byCard, cash, received > cash ? received : null, null);
    }

    /// <summary>Returns the problem, or null when the card can take this part of the receipt.</summary>
    public static string? CheckCard(decimal total, decimal card) =>
        card != Math.Round(card, 2) ? "Не больше двух знаков после запятой."
        : card <= 0 ? "Обе суммы, по карте и наличными, должны быть больше нуля."
        : card >= total ? $"По карте {card:0.00} — это не меньше суммы чека {total:0.00}. Нажмите «Карта»."
        : null;

    private static MixedPayment Fail(string problem) => new(0m, 0m, null, problem);
}
