using DevExpress.Xpo;

namespace MarketPos.BackOffice.Xpo;

[Persistent("fin_documentfinancetype")]
[DeferredDeletion(false)]
public class WebFinDocumentFinanceType : XPCustomObject
{
    public WebFinDocumentFinanceType(Session session) : base(session)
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

    private string _acronym = string.Empty;

    [Size(10)]
    public string Acronym
    {
        get => _acronym;
        set => SetPropertyValue(nameof(Acronym), ref _acronym, value);
    }
}

[Persistent("fin_documentfinancemaster")]
[DeferredDeletion(false)]
public class WebFinDocumentFinanceMaster : XPCustomObject
{
    public WebFinDocumentFinanceMaster(Session session) : base(session)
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

    private DateTime _date;

    public DateTime Date
    {
        get => _date;
        set => SetPropertyValue(nameof(Date), ref _date, value);
    }

    private string _documentNumber = string.Empty;

    [Size(50)]
    public string DocumentNumber
    {
        get => _documentNumber;
        set => SetPropertyValue(nameof(DocumentNumber), ref _documentNumber, value);
    }

    private string _documentStatusStatus = string.Empty;

    [Size(1)]
    public string DocumentStatusStatus
    {
        get => _documentStatusStatus;
        set => SetPropertyValue(nameof(DocumentStatusStatus), ref _documentStatusStatus, value);
    }

    private string _entityName = string.Empty;

    [Size(512)]
    public string EntityName
    {
        get => _entityName;
        set => SetPropertyValue(nameof(EntityName), ref _entityName, value);
    }

    private string _entityFiscalNumber = string.Empty;

    [Size(100)]
    public string EntityFiscalNumber
    {
        get => _entityFiscalNumber;
        set => SetPropertyValue(nameof(EntityFiscalNumber), ref _entityFiscalNumber, value);
    }

    private decimal _totalNet;
    public decimal TotalNet
    {
        get => _totalNet;
        set => SetPropertyValue(nameof(TotalNet), ref _totalNet, value);
    }

    private decimal _totalTax;
    public decimal TotalTax
    {
        get => _totalTax;
        set => SetPropertyValue(nameof(TotalTax), ref _totalTax, value);
    }

    private decimal _totalFinal;
    public decimal TotalFinal
    {
        get => _totalFinal;
        set => SetPropertyValue(nameof(TotalFinal), ref _totalFinal, value);
    }

    private bool _payed;
    public bool Payed
    {
        get => _payed;
        set => SetPropertyValue(nameof(Payed), ref _payed, value);
    }

    private WebFinDocumentFinanceType? _documentType;

    [Persistent("DocumentType")]
    public WebFinDocumentFinanceType? DocumentType
    {
        get => _documentType;
        set => SetPropertyValue(nameof(DocumentType), ref _documentType, value);
    }

    private bool _disabled;
    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("fin_documentfinancedetail")]
[DeferredDeletion(false)]
public class WebFinDocumentFinanceDetail : XPCustomObject
{
    public WebFinDocumentFinanceDetail(Session session) : base(session)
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

    private decimal _quantity;
    public decimal Quantity
    {
        get => _quantity;
        set => SetPropertyValue(nameof(Quantity), ref _quantity, value);
    }

    private decimal _price;
    public decimal Price
    {
        get => _price;
        set => SetPropertyValue(nameof(Price), ref _price, value);
    }

    private decimal _vat;
    public decimal Vat
    {
        get => _vat;
        set => SetPropertyValue(nameof(Vat), ref _vat, value);
    }

    private decimal _totalFinal;
    public decimal TotalFinal
    {
        get => _totalFinal;
        set => SetPropertyValue(nameof(TotalFinal), ref _totalFinal, value);
    }

    private WebFinDocumentFinanceMaster? _documentMaster;

    [Persistent("DocumentMaster")]
    public WebFinDocumentFinanceMaster? DocumentMaster
    {
        get => _documentMaster;
        set => SetPropertyValue(nameof(DocumentMaster), ref _documentMaster, value);
    }

    private bool _disabled;
    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("sys_userdetail")]
[DeferredDeletion(false)]
public class WebSysUserDetail : XPCustomObject
{
    public WebSysUserDetail(Session session) : base(session)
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
