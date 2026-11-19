using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface IUserAppService
{
    IReadOnlyList<UserListItem> Search(string? query, int take = 100);
}

public sealed class UserAppService : IUserAppService
{
    private readonly ScopedXpoSession _xpo;

    public UserAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public IReadOnlyList<UserListItem> Search(string? query, int take = 100)
    {
        List<WebSysUserDetail> rows = _xpo.Session.Query<WebSysUserDetail>()
            .OrderBy(u => u.Code)
            .Take(Math.Max(take * 3, 100))
            .ToList();

        IEnumerable<WebSysUserDetail> filtered = rows;
        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            filtered = rows.Where(u =>
                (u.CodeInternal?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (u.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                u.Code.ToString().Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.Take(take).Select(Map).ToList();
    }

    private static UserListItem Map(WebSysUserDetail u)
    {
        string name = u.Name ?? string.Empty;
        bool maybeEncrypted = name.Length > 0 && name.Any(ch => ch < 32 || (ch > 126 && ch < 160));
        string display = string.IsNullOrWhiteSpace(name)
            ? $"#{u.Code}"
            : maybeEncrypted
                ? $"(encrypted) #{u.Code}"
                : name;
        return new UserListItem(u.Oid, u.Code, u.CodeInternal ?? string.Empty, display, u.Disabled, maybeEncrypted);
    }
}
