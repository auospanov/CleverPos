using DevExpress.Xpo;

namespace MarketPos.BackOffice.Xpo;

[Persistent("fin_configurationpaymentmethod")]
[DeferredDeletion(false)]
public class WebFinConfigurationPaymentMethod : XPCustomObject
{
    public WebFinConfigurationPaymentMethod(Session session) : base(session)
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

    [Size(50)]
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

[Persistent("cfg_configurationcurrency")]
[DeferredDeletion(false)]
public class WebCfgConfigurationCurrency : XPCustomObject
{
    public WebCfgConfigurationCurrency(Session session) : base(session)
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

    private string _acronym = string.Empty;

    [Size(10)]
    public string Acronym
    {
        get => _acronym;
        set => SetPropertyValue(nameof(Acronym), ref _acronym, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}
