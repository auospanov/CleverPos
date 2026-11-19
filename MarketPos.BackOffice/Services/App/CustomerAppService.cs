using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface ICustomerAppService
{
    IReadOnlyList<CustomerListItem> Search(string? query, int take = 100);
}

public sealed class CustomerAppService : ICustomerAppService
{
    private readonly ScopedXpoSession _xpo;

    public CustomerAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public IReadOnlyList<CustomerListItem> Search(string? query, int take = 100)
    {
        Session session = _xpo.Session;
        List<WebErpCustomer> rows = session.Query<WebErpCustomer>()
            .Where(c => !c.Disabled)
            .OrderBy(c => c.Code)
            .Take(Math.Max(take * 3, 100))
            .ToList();

        IEnumerable<WebErpCustomer> filtered = rows;
        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            filtered = rows.Where(c =>
                (c.CodeInternal?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (c.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                c.Code.ToString().Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.Take(take).Select(Map).ToList();
    }

    private static CustomerListItem Map(WebErpCustomer c)
    {
        string name = c.Name ?? string.Empty;
        bool maybeEncrypted = name.Length > 0 && name.Any(ch => ch < 32 || (ch > 126 && ch < 160));
        string display = string.IsNullOrWhiteSpace(name)
            ? $"#{c.Code}"
            : maybeEncrypted
                ? $"(encrypted) #{c.Code}"
                : name;
        return new CustomerListItem(c.Oid, c.Code, c.CodeInternal ?? string.Empty, display, maybeEncrypted);
    }
}
