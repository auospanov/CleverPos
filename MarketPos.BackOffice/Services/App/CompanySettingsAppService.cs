using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface ICompanySettingsAppService
{
    CompanySettingsDto Get();
    void Save(CompanySettingsDto dto);
}

public sealed class CompanySettingsDto
{
    public string CompanyName { get; set; } = string.Empty;
    public string BusinessName { get; set; } = string.Empty;
    public string FiscalNumber { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

public sealed class CompanySettingsAppService : ICompanySettingsAppService
{
    public static readonly string[] CompanyTokens =
    {
        "COMPANY_NAME",
        "COMPANY_BUSINESS_NAME",
        "COMPANY_FISCALNUMBER",
        "COMPANY_ADDRESS",
        "COMPANY_CITY",
        "COMPANY_POSTALCODE",
        "COMPANY_TELEPHONE",
        "COMPANY_EMAIL"
    };

    private readonly ScopedXpoSession _xpo;

    public CompanySettingsAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public CompanySettingsDto Get()
    {
        Dictionary<string, string> map = LoadMap();
        return new CompanySettingsDto
        {
            CompanyName = Get(map, "COMPANY_NAME"),
            BusinessName = Get(map, "COMPANY_BUSINESS_NAME"),
            FiscalNumber = Get(map, "COMPANY_FISCALNUMBER"),
            Address = Get(map, "COMPANY_ADDRESS"),
            City = Get(map, "COMPANY_CITY"),
            PostalCode = Get(map, "COMPANY_POSTALCODE"),
            Phone = Get(map, "COMPANY_TELEPHONE"),
            Email = Get(map, "COMPANY_EMAIL")
        };
    }

    public void Save(CompanySettingsDto dto)
    {
        Session session = _xpo.Session;
        SetValue(session, "COMPANY_NAME", dto.CompanyName);
        SetValue(session, "COMPANY_BUSINESS_NAME", dto.BusinessName);
        SetValue(session, "COMPANY_FISCALNUMBER", dto.FiscalNumber);
        SetValue(session, "COMPANY_ADDRESS", dto.Address);
        SetValue(session, "COMPANY_CITY", dto.City);
        SetValue(session, "COMPANY_POSTALCODE", dto.PostalCode);
        SetValue(session, "COMPANY_TELEPHONE", dto.Phone);
        SetValue(session, "COMPANY_EMAIL", dto.Email);
    }

    private Dictionary<string, string> LoadMap()
    {
        HashSet<string> tokens = new(CompanyTokens, StringComparer.OrdinalIgnoreCase);
        return _xpo.Session.Query<WebCfgPreferenceParameter>()
            .Where(p => !p.Disabled)
            .ToList()
            .Where(p => tokens.Contains(p.Token))
            .GroupBy(p => p.Token, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }

    private static string Get(Dictionary<string, string> map, string token) =>
        map.TryGetValue(token, out string? v) ? v : string.Empty;

    private static void SetValue(Session session, string token, string? value)
    {
        WebCfgPreferenceParameter? row = session.Query<WebCfgPreferenceParameter>()
            .ToList()
            .FirstOrDefault(p => string.Equals(p.Token, token, StringComparison.OrdinalIgnoreCase));
        if (row == null)
        {
            // Do not invent new preference rows — seed belongs to thick-client schema.
            return;
        }

        row.Value = value ?? string.Empty;
        session.Save(row);
    }
}
