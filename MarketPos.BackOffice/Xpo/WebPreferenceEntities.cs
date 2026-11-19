using DevExpress.Xpo;

namespace MarketPos.BackOffice.Xpo;

[Persistent("cfg_configurationpreferenceparameter")]
[DeferredDeletion(false)]
public class WebCfgPreferenceParameter : XPCustomObject
{
    public WebCfgPreferenceParameter(Session session) : base(session)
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

    [Size(100)]
    public string Token
    {
        get => _token;
        set => SetPropertyValue(nameof(Token), ref _token, value);
    }

    private string _value = string.Empty;

    [Size(SizeAttribute.Unlimited)]
    public string Value
    {
        get => _value;
        set => SetPropertyValue(nameof(Value), ref _value, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}
