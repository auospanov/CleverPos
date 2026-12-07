namespace MarketPos.BackOffice.Options;

public class OwnerAuthClientOptions
{
    public const string SectionName = "OwnerAuth";

    public string JwtIssuer { get; set; } = "https://api.dominium.kz";
    public string JwtAudience { get; set; } = "dominium.kz";

    /// <summary>Must match License.Api OwnerAuth:JwtSigningKey. No fallback: empty key = startup error.</summary>
    public string JwtSigningKey { get; set; } = string.Empty;

    public string CabinetLoginUrl { get; set; } = "http://localhost:5088/cabinet/login";
}
