using DevExpress.Xpo;

namespace MarketPos.BackOffice.Xpo;

/// <summary>
/// Thin XPO mappings onto the existing thick-client tables (same schema, not a second model).
/// </summary>
[Persistent("fin_article")]
[DeferredDeletion(false)]
public class WebFinArticle : XPCustomObject
{
    public WebFinArticle(Session session) : base(session)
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

    private string _code = string.Empty;

    [Size(25)]
    public string Code
    {
        get => _code;
        set => SetPropertyValue(nameof(Code), ref _code, value);
    }

    private string _designation = string.Empty;

    [Size(256)]
    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private string? _barCode;

    [Size(100)]
    public string? BarCode
    {
        get => _barCode;
        set => SetPropertyValue(nameof(BarCode), ref _barCode, value);
    }

    private decimal _price1;

    public decimal Price1
    {
        get => _price1;
        set => SetPropertyValue(nameof(Price1), ref _price1, value);
    }

    private WebCfgUnitMeasure? _unitMeasure;

    [Persistent("UnitMeasure")]
    public WebCfgUnitMeasure? UnitMeasure
    {
        get => _unitMeasure;
        set => SetPropertyValue(nameof(UnitMeasure), ref _unitMeasure, value);
    }

    private bool _useWeighingBalance;

    public bool UseWeighingBalance
    {
        get => _useWeighingBalance;
        set => SetPropertyValue(nameof(UseWeighingBalance), ref _useWeighingBalance, value);
    }

    private decimal _accounting;

    public decimal Accounting
    {
        get => _accounting;
        set => SetPropertyValue(nameof(Accounting), ref _accounting, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("cfg_configurationunitmeasure")]
[DeferredDeletion(false)]
public class WebCfgUnitMeasure : XPCustomObject
{
    public WebCfgUnitMeasure(Session session) : base(session)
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

    private uint _ord;

    public uint Ord
    {
        get => _ord;
        set => SetPropertyValue(nameof(Ord), ref _ord, value);
    }

    private uint _code;

    public uint Code
    {
        get => _code;
        set => SetPropertyValue(nameof(Code), ref _code, value);
    }

    private string _designation = string.Empty;

    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private string? _acronym;

    public string? Acronym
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

[Persistent("fin_warehouse")]
[DeferredDeletion(false)]
public class WebFinWarehouse : XPCustomObject
{
    public WebFinWarehouse(Session session) : base(session)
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

    private string _code = string.Empty;

    public string Code
    {
        get => _code;
        set => SetPropertyValue(nameof(Code), ref _code, value);
    }

    private string _designation = string.Empty;

    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private bool _isDefault;

    public bool IsDefault
    {
        get => _isDefault;
        set => SetPropertyValue(nameof(IsDefault), ref _isDefault, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("fin_articlewarehouse")]
[DeferredDeletion(false)]
public class WebFinArticleWarehouse : XPCustomObject
{
    public WebFinArticleWarehouse(Session session) : base(session)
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

    private WebFinArticle? _article;

    [Persistent("Article")]
    public WebFinArticle? Article
    {
        get => _article;
        set => SetPropertyValue(nameof(Article), ref _article, value);
    }

    private WebFinWarehouse? _warehouse;

    [Persistent("Warehouse")]
    public WebFinWarehouse? Warehouse
    {
        get => _warehouse;
        set => SetPropertyValue(nameof(Warehouse), ref _warehouse, value);
    }

    private decimal _quantity;

    public decimal Quantity
    {
        get => _quantity;
        set => SetPropertyValue(nameof(Quantity), ref _quantity, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

/// <summary>
/// Customer PII fields may be SoftVendor-encrypted in DB; list uses Code/CodeInternal primarily.
/// </summary>
[Persistent("erp_customer")]
[DeferredDeletion(false)]
public class WebErpCustomer : XPCustomObject
{
    public WebErpCustomer(Session session) : base(session)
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

    private uint _code;

    public uint Code
    {
        get => _code;
        set => SetPropertyValue(nameof(Code), ref _code, value);
    }

    private string _codeInternal = string.Empty;

    [Size(30)]
    public string CodeInternal
    {
        get => _codeInternal;
        set => SetPropertyValue(nameof(CodeInternal), ref _codeInternal, value);
    }

    private string _name = string.Empty;

    [Size(512)]
    public string Name
    {
        get => _name;
        set => SetPropertyValue(nameof(Name), ref _name, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}
