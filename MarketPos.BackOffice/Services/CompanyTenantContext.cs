namespace MarketPos.BackOffice.Services;

public interface ICompanyTenantContext
{
    Guid? LicenseId { get; }
    string? CompanyName { get; }
    string? ConnectionString { get; }
    string? PosProvider { get; }
    bool IsSelected { get; }

    void Select(Guid licenseId, string companyName, string connectionString, string posProvider);
    void Clear();
}

/// <summary>Scoped per Blazor circuit — selected company for XPO Session.</summary>
public sealed class CompanyTenantContext : ICompanyTenantContext
{
    public Guid? LicenseId { get; private set; }
    public string? CompanyName { get; private set; }
    public string? ConnectionString { get; private set; }
    public string? PosProvider { get; private set; }
    public bool IsSelected => !string.IsNullOrWhiteSpace(ConnectionString);

    public void Select(Guid licenseId, string companyName, string connectionString, string posProvider)
    {
        LicenseId = licenseId;
        CompanyName = companyName;
        ConnectionString = connectionString;
        PosProvider = posProvider;
    }

    public void Clear()
    {
        LicenseId = null;
        CompanyName = null;
        ConnectionString = null;
        PosProvider = null;
    }
}
