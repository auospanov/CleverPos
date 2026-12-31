namespace MarketPos.BackOffice.Services.App;

/// <summary>Discount as the cashier typed it: percent, or a sum off the whole line / receipt.</summary>
public sealed record SaleDiscount(decimal Value, bool IsPercent)
{
    /// <summary>Returns the problem, or null.</summary>
    public string? Check() =>
        Value <= 0 ? "Скидка должна быть больше нуля."
        : Value != Math.Round(Value, 2) ? "Не больше двух знаков после запятой."
        : IsPercent && Value >= 100 ? "Скидка должна быть меньше 100 %."
        : null;

    public decimal AmountOf(decimal sum) =>
        IsPercent ? Math.Round(sum * Value / 100m, 2, MidpointRounding.AwayFromZero) : Value;

    /// <summary>For the LogicPOS percent columns: as typed, or worked out from the sum.</summary>
    internal decimal PercentOf(decimal sum) =>
        IsPercent ? Value : sum > 0 ? Math.Round(Value / sum * 100m, 4, MidpointRounding.AwayFromZero) : 0m;
}

public sealed record PriceLine(string Name, decimal Price, decimal Quantity, SaleDiscount? Discount = null);

/// <param name="Discount">Everything taken off: the line's own discount and its share of the receipt discount.</param>
/// <param name="OwnPercent">The line's own discount only.</param>
public sealed record PricedLine(decimal Gross, decimal Discount, decimal OwnPercent)
{
    public decimal Total => Gross - Discount;
}

/// <param name="Problem">When set, the discounts could not be applied and the lines are priced without them.</param>
public sealed record PricedReceipt(IReadOnlyList<PricedLine> Lines, decimal ReceiptPercent, string? Problem)
{
    public decimal Gross => Lines.Sum(l => l.Gross);
    public decimal Discount => Lines.Sum(l => l.Discount);
    public decimal Total => Gross - Discount;
}

/// <summary>
/// One calculation for the screen and for the saved document. A receipt discount is spread over the lines, so
/// returns, the OFD and LogicPOS reports see what was really paid for each article.
/// </summary>
public static class PosDiscounts
{
    /// <summary>Spreading a receipt discount may round a line by one tiyn.</summary>
    private const decimal RoundingTolerance = 0.01m;

    public static PricedReceipt Price(IReadOnlyList<PriceLine> lines, SaleDiscount? receipt)
    {
        decimal[] gross = lines.Select(l => Math.Round(l.Price * l.Quantity, 2, MidpointRounding.AwayFromZero)).ToArray();
        decimal[] off = new decimal[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Discount is not SaleDiscount d)
            {
                continue;
            }

            off[i] = d.AmountOf(gross[i]);
            string? problem = d.Check() ?? (gross[i] > 0 && off[i] >= gross[i] ? $"скидка {off[i]:0.00} не меньше суммы {gross[i]:0.00}." : null);
            if (problem != null || gross[i] <= 0)
            {
                return Undiscounted($"«{lines[i].Name}»: {problem ?? "скидка на бесплатный товар."}");
            }
        }

        decimal receiptPercent = 0m;
        if (receipt != null)
        {
            decimal[] net = gross.Zip(off, (g, o) => g - o).ToArray();
            decimal sum = net.Sum();
            decimal amount = receipt.AmountOf(sum);
            if (receipt.Check() is string problem)
            {
                return Undiscounted("Скидка на чек: " + problem);
            }

            if (amount >= sum)
            {
                return Undiscounted($"Скидка на чек {amount:0.00} не меньше суммы {sum:0.00}.");
            }

            receiptPercent = receipt.PercentOf(sum);
            decimal[] share = Spread(amount, net, sum);
            for (int i = 0; i < off.Length; i++)
            {
                off[i] += share[i];
                if (gross[i] > 0 && off[i] >= gross[i])
                {
                    return Undiscounted($"Скидка на чек слишком большая: «{lines[i].Name}» стал бы бесплатным.");
                }
            }
        }

        return new PricedReceipt(
            lines.Select((l, i) => new PricedLine(gross[i], off[i], l.Discount?.PercentOf(gross[i]) ?? 0m)).ToList(),
            receiptPercent,
            null);

        PricedReceipt Undiscounted(string problem) =>
            new(gross.Select(g => new PricedLine(g, 0m, 0m)).ToList(), 0m, problem);
    }

    /// <summary>True when the line got more than <paramref name="percent"/> off, all discounts together.</summary>
    public static bool Exceeds(decimal gross, decimal discount, decimal percent) =>
        discount > 0 && (percent <= 0 || discount > Math.Round(gross * percent / 100m, 2, MidpointRounding.AwayFromZero) + RoundingTolerance);

    /// <summary>In proportion to the lines, to the tiyn; the shares always add up to the amount.</summary>
    private static decimal[] Spread(decimal amount, decimal[] net, decimal sum)
    {
        decimal[] exact = net.Select(n => amount * n / sum).ToArray();
        decimal[] share = exact.Select(e => Math.Floor(e * 100m) / 100m).ToArray();
        int left = (int)Math.Round((amount - share.Sum()) * 100m);
        foreach (int i in Enumerable.Range(0, net.Length).OrderByDescending(i => exact[i] - share[i]).ThenByDescending(i => net[i]).Take(left))
        {
            share[i] += 0.01m;
        }

        return share;
    }
}
