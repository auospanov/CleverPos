using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

/// <summary>LogicPOS permission tokens the web POS checks (sys_userpermissionitem.Token).</summary>
public static class PosPermissions
{
    /// <summary>Open / close shift, cash in / out (desktop: «Work Sessions :: All Operations»).</summary>
    public const string Shift = "WORKSESSION_ALL";

    /// <summary>Sale returns (credit notes).</summary>
    public const string Return = "FINANCE_DOCUMENT_CANCEL_DOCUMENT";

    /// <summary>Remove or reduce a line already in the receipt (desktop: «Ticket List :: Remove Items»).</summary>
    public const string RemoveFromCart = "TICKETLIST_DELETE";

    /// <summary>Discount above the cashier's limit (desktop: «Ticket List :: Update Price»).</summary>
    public const string Discount = "TICKETLIST_CHANGE_PRICE";

    public static string Describe(string token) => token switch
    {
        Shift => "операции со сменой",
        Return => "возврат",
        RemoveFromCart => "удаление из чека",
        Discount => "скидка выше предела кассира",
        _ => token
    };
}

/// <summary>Same scheme as LogicPOS CryptographyUtils: "salt*base64(SHA512(salt + pin))", 6-byte salt.</summary>
public static class PinHasher
{
    private const string Delimiter = "*";

    public static string Hash(string pin)
    {
        string salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(6));
        return salt + Delimiter + Salted(pin, salt);
    }

    /// <summary>An empty stored PIN never matches (the desktop lets it in; the web does not).</summary>
    public static bool Verify(string? stored, string? pin)
    {
        if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(pin))
        {
            return false;
        }

        int pos = stored.IndexOf(Delimiter, StringComparison.Ordinal);
        if (pos <= 0)
        {
            // Old databases keep the PIN in plain text.
            return FixedEquals(stored, pin);
        }

        string expected = stored[(pos + Delimiter.Length)..];
        // Second form: hashes made by an old desktop bug that salted with the literal "System.Byte[]".
        return FixedEquals(expected, Salted(pin, stored[..pos])) || FixedEquals(expected, Salted(pin, "System.Byte[]"));
    }

    private static string Salted(string value, string salt) =>
        Convert.ToBase64String(SHA512.HashData(Encoding.UTF8.GetBytes(salt + value)));

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>Who performs an operation, and who approved it with their PIN when the cashier lacks the right.</summary>
public sealed record PosActor(Guid CashierOid, Guid? ApproverOid = null);

/// <summary>
/// Server-side checks inside the operation's unit of work: the cashier is active and (cashier or approver) holds the
/// permission. Permissions are re-read from the database, so a right removed in LogicPOS stops working at once.
/// </summary>
public static class PosOperatorGate
{
    public static WebSysUserDetail RequireUser(Session session, Guid userOid) =>
        session.GetObjectByKey<WebSysUserDetail>(userOid) is { Disabled: false } u
            ? u
            : throw new InvalidOperationException("Кассир не найден или отключён. Войдите заново.");

    public static WebSysUserDetail Require(Session session, PosActor actor, string? permission)
    {
        WebSysUserDetail cashier = RequireUser(session, actor.CashierOid);
        if (permission == null || HasPermission(session, cashier, permission))
        {
            return cashier;
        }

        if (actor.ApproverOid is Guid approverOid &&
            session.GetObjectByKey<WebSysUserDetail>(approverOid) is { Disabled: false } approver &&
            HasPermission(session, approver, permission))
        {
            return cashier;
        }

        throw new InvalidOperationException($"Нет права «{PosPermissions.Describe(permission)}». Нужно подтверждение старшего кассира.");
    }

    public static bool HasPermission(Session session, WebSysUserDetail user, string permission)
    {
        Guid? profileOid = user.Profile is { Disabled: false } p ? p.Oid : null;
        return profileOid != null && session.Query<WebSysUserPermissionProfile>().Any(x =>
            x.Granted && !x.Disabled &&
            x.UserProfile != null && x.UserProfile.Oid == profileOid &&
            x.PermissionItem != null && x.PermissionItem.Token == permission);
    }

    public static HashSet<string> Permissions(Session session, WebSysUserDetail user)
    {
        Guid? profileOid = user.Profile is { Disabled: false } p ? p.Oid : null;
        if (profileOid == null)
        {
            return new HashSet<string>();
        }

        return session.Query<WebSysUserPermissionProfile>()
            .Where(x => x.Granted && !x.Disabled && x.UserProfile != null && x.UserProfile.Oid == profileOid && x.PermissionItem != null)
            .Select(x => x.PermissionItem!.Token)
            .ToList()
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Display name; names encrypted by the desktop (SoftVendor) show as "#code".</summary>
    public static string DisplayName(WebSysUserDetail u)
    {
        string name = u.Name ?? string.Empty;
        bool encrypted = name.Any(ch => ch < 32 || (ch > 126 && ch < 160));
        return string.IsNullOrWhiteSpace(name) || encrypted ? $"Пользователь #{u.Code}" : name.Trim();
    }
}

public interface ICashierAuthService
{
    /// <summary>Active users that can log in (have a PIN).</summary>
    IReadOnlyList<CashierListItem> ListCashiers();

    /// <summary>Active users holding the permission, for a supervisor approval.</summary>
    IReadOnlyList<CashierListItem> ListApprovers(string permission);

    PinResult Login(Guid userOid, string pin);

    /// <summary>Required when LogicPOS flagged the PIN for reset (PasswordReset).</summary>
    PinResult ChangePin(Guid userOid, string currentPin, string newPin);

    /// <summary>Checks a supervisor PIN for one permission.</summary>
    PinResult Approve(Guid userOid, string pin, string permission);

    /// <summary>Fresh state of a logged-in cashier (null if disabled meanwhile).</summary>
    PosOperator? Reload(Guid userOid);
}

public sealed class CashierAuthService : ICashierAuthService
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

    // Per user, across circuits of this instance: 5 wrong PINs lock the user for 5 minutes.
    private static readonly ConcurrentDictionary<Guid, (int Failures, DateTime LockedUntilUtc)> Failures = new();

    private readonly ScopedXpoSession _xpo;
    private readonly BusinessClock _clock;
    private readonly ILogger<CashierAuthService> _logger;

    public CashierAuthService(ScopedXpoSession xpo, BusinessClock clock, ILogger<CashierAuthService> logger)
    {
        _xpo = xpo;
        _clock = clock;
        _logger = logger;
    }

    public IReadOnlyList<CashierListItem> ListCashiers()
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        return uow.Query<WebSysUserDetail>()
            .Where(u => !u.Disabled && u.AccessPin != null && u.AccessPin != string.Empty)
            .OrderBy(u => u.Code)
            .ToList()
            .Select(u => new CashierListItem(u.Oid, PosOperatorGate.DisplayName(u), u.Profile?.Designation))
            .ToList();
    }

    public IReadOnlyList<CashierListItem> ListApprovers(string permission)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        return uow.Query<WebSysUserDetail>()
            .Where(u => !u.Disabled && u.AccessPin != null && u.AccessPin != string.Empty)
            .OrderBy(u => u.Code)
            .ToList()
            .Where(u => PosOperatorGate.HasPermission(uow, u, permission))
            .Select(u => new CashierListItem(u.Oid, PosOperatorGate.DisplayName(u), u.Profile?.Designation))
            .ToList();
    }

    public PinResult Login(Guid userOid, string pin)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        (WebSysUserDetail? user, string? error) = Check(uow, userOid, pin);
        if (user == null)
        {
            return PinResult.Fail(error!);
        }

        PosOperator op = ToOperator(uow, user);
        return user.PasswordReset
            ? new PinResult(true, "Задайте новый PIN.", op, MustChangePin: true)
            : new PinResult(true, $"Кассир: {op.Name}", op, MustChangePin: false);
    }

    public PinResult ChangePin(Guid userOid, string currentPin, string newPin)
    {
        newPin = (newPin ?? string.Empty).Trim();
        if (newPin.Length < 4 || newPin.Length > 12 || !newPin.All(char.IsAsciiDigit))
        {
            return PinResult.Fail("PIN — от 4 до 12 цифр.");
        }

        if (newPin.Distinct().Count() == 1)
        {
            return PinResult.Fail("PIN из одинаковых цифр слишком простой.");
        }

        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        (WebSysUserDetail? user, string? error) = Check(uow, userOid, currentPin);
        if (user == null)
        {
            return PinResult.Fail(error!);
        }

        if (PinHasher.Verify(user.AccessPin, newPin))
        {
            return PinResult.Fail("Новый PIN совпадает со старым.");
        }

        user.AccessPin = PinHasher.Hash(newPin);
        user.PasswordReset = false;
        user.PasswordResetDate = _clock.Now;
        uow.CommitChanges();
        _logger.LogInformation("PIN changed for user {User}", user.Oid);

        PosOperator op = ToOperator(uow, user);
        return new PinResult(true, $"PIN изменён. Кассир: {op.Name}", op, MustChangePin: false);
    }

    public PinResult Approve(Guid userOid, string pin, string permission)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        (WebSysUserDetail? user, string? error) = Check(uow, userOid, pin);
        if (user == null)
        {
            return PinResult.Fail(error!);
        }

        if (!PosOperatorGate.HasPermission(uow, user, permission))
        {
            return PinResult.Fail($"У {PosOperatorGate.DisplayName(user)} нет права «{PosPermissions.Describe(permission)}».");
        }

        _logger.LogInformation("User {Approver} approved {Permission}", user.Oid, permission);
        return new PinResult(true, $"Подтвердил: {PosOperatorGate.DisplayName(user)}", ToOperator(uow, user), MustChangePin: false);
    }

    public PosOperator? Reload(Guid userOid)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        return uow.GetObjectByKey<WebSysUserDetail>(userOid) is { Disabled: false } u ? ToOperator(uow, u) : null;
    }

    private (WebSysUserDetail? User, string? Error) Check(Session uow, Guid userOid, string pin)
    {
        DateTime nowUtc = DateTime.UtcNow;
        if (Failures.TryGetValue(userOid, out var f) && f.LockedUntilUtc > nowUtc)
        {
            int minutes = (int)Math.Ceiling((f.LockedUntilUtc - nowUtc).TotalMinutes);
            return (null, $"Слишком много неверных PIN. Попробуйте через {minutes} мин.");
        }

        WebSysUserDetail? user = uow.GetObjectByKey<WebSysUserDetail>(userOid);
        if (user == null || user.Disabled)
        {
            return (null, "Пользователь не найден или отключён.");
        }

        if (string.IsNullOrEmpty(user.AccessPin))
        {
            return (null, "У пользователя не задан PIN. Задайте его в LogicPOS.");
        }

        if (!PinHasher.Verify(user.AccessPin, (pin ?? string.Empty).Trim()))
        {
            (int failures, _) = Failures.AddOrUpdate(
                userOid,
                _ => (1, DateTime.MinValue),
                (_, old) => old.LockedUntilUtc > DateTime.MinValue && old.LockedUntilUtc <= nowUtc ? (1, DateTime.MinValue) : (old.Failures + 1, DateTime.MinValue));
            if (failures >= MaxFailures)
            {
                Failures[userOid] = (failures, nowUtc + LockTime);
                _logger.LogWarning("User {User} locked after {Failures} wrong PINs", userOid, failures);
                return (null, $"Неверный PIN. Вход заблокирован на {LockTime.TotalMinutes:0} мин.");
            }

            return (null, $"Неверный PIN (осталось попыток: {MaxFailures - failures}).");
        }

        Failures.TryRemove(userOid, out _);
        return (user, null);
    }

    private static PosOperator ToOperator(Session uow, WebSysUserDetail u) =>
        new(u.Oid, PosOperatorGate.DisplayName(u), u.CodeInternal ?? string.Empty, u.Profile?.Designation, PosOperatorGate.Permissions(uow, u));
}

public sealed record CashierListItem(Guid Oid, string Name, string? Profile);

/// <summary>A verified user. Permissions are a snapshot for the UI; operations re-check them in the database.</summary>
public sealed record PosOperator(Guid UserOid, string Name, string CodeInternal, string? Profile, IReadOnlySet<string> Permissions)
{
    public bool Can(string permission) => Permissions.Contains(permission);
}

public sealed record PinResult(bool Ok, string Message, PosOperator? Operator, bool MustChangePin)
{
    public static PinResult Fail(string message) => new(false, message, null, false);
}
