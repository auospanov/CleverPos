using System.Globalization;

namespace MarketPos.BackOffice.Services.App;

/// <summary>Unit of measure as the POS and the OFD need it.</summary>
/// <param name="OkeiCode">National classifier code, the OFD's <c>UnitCode</c>.</param>
/// <param name="Measured">Weighed or measured: the POS asks for the quantity instead of adding one piece.</param>
public sealed record PosUnit(string Label, int OkeiCode, bool Measured)
{
    private static readonly PosUnit Piece = new("шт", 796, false);

    /// <summary>LogicPOS keeps only an acronym (Un, Kg, Lt …). Anything unknown is sold as pieces.</summary>
    public static PosUnit From(string? acronym) => acronym?.Trim().TrimEnd('.').ToLowerInvariant() switch
    {
        "kg" or "кг" => new PosUnit("кг", 166, true),
        "g" or "gr" or "г" or "гр" => new PosUnit("г", 163, true),
        "l" or "lt" or "л" => new PosUnit("л", 112, true),
        "m" or "mt" or "м" => new PosUnit("м", 6, true),
        "m2" or "м2" or "м²" => new PosUnit("м²", 55, true),
        "m3" or "м3" or "м³" => new PosUnit("м³", 113, true),
        "hr" or "h" or "ч" => new PosUnit("ч", 356, false),
        _ => Piece
    };
}

/// <summary>Numbers typed by a cashier: comma or point, spaces allowed.</summary>
public static class PosNumbers
{
    public const int QuantityDecimals = 3;
    public const decimal MaxQuantity = 100_000m;

    /// <summary>More change than this is a typo or a barcode scanned into the amount field.</summary>
    public const decimal MaxChange = 100_000m;

    public static bool TryParse(string? text, int maxDecimals, out decimal value)
    {
        string s = (text ?? string.Empty).Replace(" ", string.Empty).Replace("\u00A0", string.Empty).Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
               value == Math.Round(value, maxDecimals);
    }

    /// <summary>Returns the problem, or null when the quantity can be sold.</summary>
    public static string? CheckQuantity(decimal quantity) =>
        quantity <= 0 ? "Количество должно быть больше нуля."
        : quantity > MaxQuantity ? "Слишком большое количество."
        : quantity != Math.Round(quantity, QuantityDecimals) ? "Не больше трёх знаков после запятой."
        : null;

    /// <summary>"3*4600001001" → 3 and the rest; without a valid multiplier the quantity is null.</summary>
    public static (decimal? Quantity, string Term) SplitMultiplier(string? query)
    {
        string q = (query ?? string.Empty).Trim();
        int star = q.IndexOf('*');
        return star > 0 && TryParse(q[..star], QuantityDecimals, out decimal n) && CheckQuantity(n) == null
            ? (n, q[(star + 1)..].Trim())
            : (null, q);
    }

    /// <summary>What a buyer is likely to hand over: the next round sums and notes above the total.</summary>
    public static IReadOnlyList<decimal> CashSuggestions(decimal total) =>
        new[] { 100m, 500m, 1000m, 2000m, 5000m, 10_000m, 20_000m }
            .Select(note => Math.Ceiling(total / note) * note)
            .Where(sum => sum > total)
            .Distinct()
            .OrderBy(sum => sum)
            .Take(5)
            .ToList();
}
