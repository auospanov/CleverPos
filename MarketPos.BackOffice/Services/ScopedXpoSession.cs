using DevExpress.Xpo;

namespace MarketPos.BackOffice.Services;

/// <summary>Scoped XPO Session bound to the selected company DB. Not a static XPOSettings.</summary>
public sealed class ScopedXpoSession : IDisposable
{
    private readonly ICompanyTenantContext _tenant;
    private readonly XpoDataLayerCache _cache;
    private Session? _session;

    public ScopedXpoSession(ICompanyTenantContext tenant, XpoDataLayerCache cache)
    {
        _tenant = tenant;
        _cache = cache;
    }

    public Session Session
    {
        get
        {
            if (_session != null)
            {
                return _session;
            }

            if (!_tenant.IsSelected || string.IsNullOrWhiteSpace(_tenant.ConnectionString))
            {
                throw new InvalidOperationException("Select a company (POS database) first.");
            }

            IDataLayer layer = _cache.GetOrCreate(_tenant.ConnectionString);
            _session = new Session(layer);
            return _session;
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }
}
