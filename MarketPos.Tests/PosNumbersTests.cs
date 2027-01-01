namespace MarketPos.Tests;

/// <summary>Numbers typed by the cashier.</summary>
public sealed class PosNumbersTests
{
    [Fact]
    public void Typed_numbers()
    {
        Check(PosNumbers.TryParse("1,25", 3, out decimal n) && n == 1.25m && PosNumbers.TryParse(" 2 000.5 ", 2, out n) && n == 2000.5m, "comma, point and spaces");
        Check(!PosNumbers.TryParse("1,2345", 3, out _) && !PosNumbers.TryParse("-1", 3, out _) && !PosNumbers.TryParse("", 3, out _)
            && !PosNumbers.TryParse("1.2.3", 3, out _) && !PosNumbers.TryParse("1e3", 3, out _), "bad numbers refused");
        Check(PosNumbers.CheckQuantity(0) != null && PosNumbers.CheckQuantity(4600001001m) != null && PosNumbers.CheckQuantity(0.001m) == null, "zero and a scanned barcode are not a quantity");
    }

    [Fact]
    public void Multiplier_before_the_barcode() =>
        Check(PosNumbers.SplitMultiplier("3*460") == (3m, "460") && PosNumbers.SplitMultiplier("0,35*сыр") == (0.35m, "сыр")
            && PosNumbers.SplitMultiplier("a*b") == (null, "a*b") && PosNumbers.SplitMultiplier("кофе") == (null, "кофе")
            && PosNumbers.SplitMultiplier(null) == (null, ""), "multiplier before the barcode");

    [Fact]
    public void Cash_suggestions() =>
        Check(PosNumbers.CashSuggestions(1250m).SequenceEqual(new[] { 1300m, 1500m, 2000m, 5000m, 10000m })
            && PosNumbers.CashSuggestions(20000m).All(x => x > 20000m), "cash suggestions");
}
