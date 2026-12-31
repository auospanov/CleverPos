namespace MarketPos.BackOffice.Services.App;

/// <summary>
/// Payment method tokens. LogicPOS seeds CREDIT_CARD / DEBIT_CARD / VISA / CASH_MACHINE for cards and MONEY for cash;
/// the web demo seed uses CARD.
/// </summary>
public static class PaymentTokens
{
    public const string Money = "MONEY";

    public const string Card = "CARD";

    /// <summary>Web POS only: part by card, the rest in cash. Never stored as a payment method.</summary>
    public const string Mixed = "MIXED";

    /// <summary>Preferred order when the web POS looks up the card payment method.</summary>
    public static readonly string[] CardAliases =
        { "CARD", "CREDIT_CARD", "DEBIT_CARD", "VISA", "CASH_MACHINE", "DEBIT", "CREDIT", "MB", "TPA" };

    public static readonly string[] CashAliases = { "MONEY", "CASH", "NUMERARIO" };

    public static bool IsCard(string? token) =>
        token != null && (CardAliases.Contains(token.Trim().ToUpperInvariant()) || token.Trim().ToUpperInvariant() == "КАРТА");

    /// <summary>Cash in the drawer. A document without a payment method counts as cash (desktop default).</summary>
    public static bool IsCash(string? token) =>
        string.IsNullOrWhiteSpace(token) || CashAliases.Contains(token.Trim().ToUpperInvariant()) || token.Trim().ToUpperInvariant() == "НАЛ";
}
