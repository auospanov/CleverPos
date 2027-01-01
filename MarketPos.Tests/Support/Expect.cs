namespace MarketPos.Tests.Support;

internal static class Expect
{
    /// <summary>The text says what must hold; it is shown when the check fails.</summary>
    public static void Check(bool ok, string what) => Assert.True(ok, what);

    public static SaleDiscount Percent(decimal value) => new(value, true);

    public static SaleDiscount Tenge(decimal value) => new(value, false);
}
