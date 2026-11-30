namespace MarketPos.BackOffice.Options;

public class OwnerAuthClientOptions
{
    public const string SectionName = "OwnerAuth";

    public string JwtIssuer { get; set; } = "https://api.dominium.kz";
    public string JwtAudience { get; set; } = "dominium.kz";
    public string JwtSigningKey { get; set; } = "CHANGE-ME-OWNER-JWT-KEY-32CHARS-MIN";
    public string CabinetLoginUrl { get; set; } = "http://localhost:5088/cabinet/login";
}
