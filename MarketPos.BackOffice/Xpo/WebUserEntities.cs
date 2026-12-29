using DevExpress.Xpo;

namespace MarketPos.BackOffice.Xpo;

// LogicPOS user profiles and permissions: sys_userprofile ← sys_userpermissionprofile (Granted) → sys_userpermissionitem (Token).

[Persistent("sys_userprofile")]
[DeferredDeletion(false)]
public class WebSysUserProfile : XPCustomObject
{
    public WebSysUserProfile(Session session) : base(session)
    {
    }

    private Guid _oid;

    [Key(true)]
    [Persistent("Oid")]
    public Guid Oid
    {
        get => _oid;
        set => SetPropertyValue(nameof(Oid), ref _oid, value);
    }

    private string _designation = string.Empty;

    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("sys_userpermissionitem")]
[DeferredDeletion(false)]
public class WebSysUserPermissionItem : XPCustomObject
{
    public WebSysUserPermissionItem(Session session) : base(session)
    {
    }

    private Guid _oid;

    [Key(true)]
    [Persistent("Oid")]
    public Guid Oid
    {
        get => _oid;
        set => SetPropertyValue(nameof(Oid), ref _oid, value);
    }

    private string _token = string.Empty;

    public string Token
    {
        get => _token;
        set => SetPropertyValue(nameof(Token), ref _token, value);
    }

    private string _designation = string.Empty;

    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("sys_userpermissionprofile")]
[DeferredDeletion(false)]
public class WebSysUserPermissionProfile : XPCustomObject
{
    public WebSysUserPermissionProfile(Session session) : base(session)
    {
    }

    private Guid _oid;

    [Key(true)]
    [Persistent("Oid")]
    public Guid Oid
    {
        get => _oid;
        set => SetPropertyValue(nameof(Oid), ref _oid, value);
    }

    private bool _granted;

    public bool Granted
    {
        get => _granted;
        set => SetPropertyValue(nameof(Granted), ref _granted, value);
    }

    private WebSysUserProfile? _userProfile;

    [Persistent("UserProfile")]
    public WebSysUserProfile? UserProfile
    {
        get => _userProfile;
        set => SetPropertyValue(nameof(UserProfile), ref _userProfile, value);
    }

    private WebSysUserPermissionItem? _permissionItem;

    [Persistent("PermissionItem")]
    public WebSysUserPermissionItem? PermissionItem
    {
        get => _permissionItem;
        set => SetPropertyValue(nameof(PermissionItem), ref _permissionItem, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}
