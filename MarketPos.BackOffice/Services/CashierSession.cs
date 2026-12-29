using MarketPos.BackOffice.Options;
using MarketPos.BackOffice.Services.App;
using Microsoft.Extensions.Options;

namespace MarketPos.BackOffice.Services;

/// <summary>
/// The cashier logged in at this POS (one Blazor circuit). Bound to the selected company; locks after
/// <see cref="BackOfficeOptions.CashierIdleLockMinutes"/> without activity.
/// </summary>
public sealed class CashierSession
{
    private readonly ICompanyTenantContext _tenant;
    private readonly TimeSpan _idleLock;
    private Guid? _licenseId;
    private DateTime _lastActivityUtc;

    public CashierSession(ICompanyTenantContext tenant, IOptions<BackOfficeOptions> options)
    {
        _tenant = tenant;
        int minutes = options.Value.CashierIdleLockMinutes;
        _idleLock = minutes > 0 ? TimeSpan.FromMinutes(minutes) : TimeSpan.MaxValue;
    }

    public PosOperator? Current => IsLoggedIn ? _current : null;

    private PosOperator? _current;

    public bool IsLoggedIn =>
        _current != null &&
        _licenseId == _tenant.LicenseId &&
        (_idleLock == TimeSpan.MaxValue || DateTime.UtcNow - _lastActivityUtc < _idleLock);

    public void SignIn(PosOperator op)
    {
        _current = op;
        _licenseId = _tenant.LicenseId;
        _lastActivityUtc = DateTime.UtcNow;
    }

    public void SignOut()
    {
        _current = null;
        _licenseId = null;
    }

    /// <summary>Refresh the snapshot (name, permissions) after the database changed.</summary>
    public void Update(PosOperator op)
    {
        if (_current?.UserOid == op.UserOid)
        {
            _current = op;
        }
    }

    /// <summary>Call on every cashier action; returns false when the POS is locked.</summary>
    public bool Touch()
    {
        if (!IsLoggedIn)
        {
            return false;
        }

        _lastActivityUtc = DateTime.UtcNow;
        return true;
    }

    public PosActor Actor(Guid? approverOid = null) =>
        new(_current?.UserOid ?? throw new InvalidOperationException("Кассир не вошёл."), approverOid);
}
