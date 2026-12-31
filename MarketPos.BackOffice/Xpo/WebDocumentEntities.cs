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

    private decimal _totalDiscount;

    /// <summary>Everything taken off: line and receipt discounts.</summary>
    public decimal TotalDiscount
    {
        get => _totalDiscount;
        set => SetPropertyValue(nameof(TotalDiscount), ref _totalDiscount, value);
    }

    private decimal _discount;

    /// <summary>Receipt discount in percent, applied after the line discounts.</summary>
    public decimal Discount
    {
        get => _discount;
        set => SetPropertyValue(nameof(Discount), ref _discount, value);
    }

    private decimal _totalDelivery;

    /// <summary>Sum received from the buyer.</summary>
    public decimal TotalDelivery
    {
        get => _totalDelivery;
        set => SetPropertyValue(nameof(TotalDelivery), ref _totalDelivery, value);
    }

    private decimal _totalChange;

    public decimal TotalChange
    {
        get => _totalChange;
        set => SetPropertyValue(nameof(TotalChange), ref _totalChange, value);
    }

    private bool _payed;
    public bool Payed
    {
        get => _payed;
        set => SetPropertyValue(nameof(Payed), ref _payed, value);
    }

    private DateTime? _payedDate;
    public DateTime? PayedDate
    {
        get => _payedDate;
        set => SetPropertyValue(nameof(PayedDate), ref _payedDate, value);
    }

    private DateTime? _createdAt;
    public DateTime? CreatedAt
    {
        get => _createdAt;
        set => SetPropertyValue(nameof(CreatedAt), ref _createdAt, value);
    }

    private decimal _totalGross;
    public decimal TotalGross
    {
        get => _totalGross;
        set => SetPropertyValue(nameof(TotalGross), ref _totalGross, value);
    }

    private string? _notes;
    [Size(SizeAttribute.Unlimited)]
    public string? Notes
    {
        get => _notes;
        set => SetPropertyValue(nameof(Notes), ref _notes, value);
    }

    private string? _documentDate;
    [Size(19)]
    public string? DocumentDate
    {
        get => _documentDate;
        set => SetPropertyValue(nameof(DocumentDate), ref _documentDate, value);
    }

    private string? _systemEntryDate;
    [Size(50)]
    public string? SystemEntryDate
    {
        get => _systemEntryDate;
        set => SetPropertyValue(nameof(SystemEntryDate), ref _systemEntryDate, value);
    }

    private WebFinDocumentFinanceType? _documentType;

    [Persistent("DocumentType")]
    public WebFinDocumentFinanceType? DocumentType
    {
        get => _documentType;
        set => SetPropertyValue(nameof(DocumentType), ref _documentType, value);
    }

    private WebFinConfigurationPaymentMethod? _paymentMethod;

    [Persistent("PaymentMethod")]
    public WebFinConfigurationPaymentMethod? PaymentMethod
    {
        get => _paymentMethod;
        set => SetPropertyValue(nameof(PaymentMethod), ref _paymentMethod, value);
    }


    private WebFinDocumentFinanceMaster? _documentParent;

    /// <summary>Source document (e.g. the sale a credit note returns).</summary>
    [Persistent("DocumentParent")]
    public WebFinDocumentFinanceMaster? DocumentParent
    {
        get => _documentParent;
        set => SetPropertyValue(nameof(DocumentParent), ref _documentParent, value);
    }

    private string? _documentStatusReason;

    [Size(50)]
    public string? DocumentStatusReason
    {
        get => _documentStatusReason;
        set => SetPropertyValue(nameof(DocumentStatusReason), ref _documentStatusReason, value);
    }

    private string? _documentStatusDate;

    [Size(19)]
    public string? DocumentStatusDate
    {
        get => _documentStatusDate;
        set => SetPropertyValue(nameof(DocumentStatusDate), ref _documentStatusDate, value);
    }

    private DateTime? _updatedAt;

    public DateTime? UpdatedAt
    {
        get => _updatedAt;
        set => SetPropertyValue(nameof(UpdatedAt), ref _updatedAt, value);
    }

    private WebCfgConfigurationCurrency? _currency;

    [Persistent("Currency")]
    public WebCfgConfigurationCurrency? Currency
    {
        get => _currency;
        set => SetPropertyValue(nameof(Currency), ref _currency, value);
    }

    private WebSysUserDetail? _createdBy;

    /// <summary>Cashier who issued the document (LogicPOS Entity.CreatedBy).</summary>
    [Persistent("CreatedBy")]
    public WebSysUserDetail? CreatedBy
    {
        get => _createdBy;
        set => SetPropertyValue(nameof(CreatedBy), ref _createdBy, value);
    }

    private WebPosTerminal? _createdWhere;

    [Persistent("CreatedWhere")]
    public WebPosTerminal? CreatedWhere
    {
        get => _createdWhere;
        set => SetPropertyValue(nameof(CreatedWhere), ref _createdWhere, value);
    }

    private string? _documentCreatorUser;

    /// <summary>Creator user CodeInternal, as the desktop stores it.</summary>
    [Size(30)]
    public string? DocumentCreatorUser
    {
        get => _documentCreatorUser;
        set => SetPropertyValue(nameof(DocumentCreatorUser), ref _documentCreatorUser, value);
    }

    private string? _documentStatusUser;

    /// <summary>CodeInternal of the user who set the current status (issue or annul).</summary>
    [Size(30)]
    public string? DocumentStatusUser
    {
        get => _documentStatusUser;
        set => SetPropertyValue(nameof(DocumentStatusUser), ref _documentStatusUser, value);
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

    private string? _unitMeasure;

    /// <summary>Acronym of the unit at the time of the sale.</summary>
    [Size(35)]
    public string? UnitMeasure
    {
        get => _unitMeasure;
        set => SetPropertyValue(nameof(UnitMeasure), ref _unitMeasure, value);
    }

    private decimal _price;
    public decimal Price
    {
        get => _price;
        set => SetPropertyValue(nameof(Price), ref _price, value);
    }

    private decimal _discount;

    /// <summary>The line's own discount in percent.</summary>
    public decimal Discount
    {
        get => _discount;
        set => SetPropertyValue(nameof(Discount), ref _discount, value);
    }

    private decimal _totalDiscount;

    /// <summary>Taken off this line, with its share of the receipt discount.</summary>
    public decimal TotalDiscount
    {
        get => _totalDiscount;
        set => SetPropertyValue(nameof(TotalDiscount), ref _totalDiscount, value);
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

    private WebFinArticle? _article;

    [Persistent("Article")]
    public WebFinArticle? Article
    {
        get => _article;
        set => SetPropertyValue(nameof(Article), ref _article, value);
    }

    private string? _warehouse;

    /// <summary>Legacy column is varchar blob (often JSON/oids), not a FK.</summary>
    [Size(SizeAttribute.Unlimited)]
    [Persistent("Warehouse")]
    public string? Warehouse
    {
        get => _warehouse;
        set => SetPropertyValue(nameof(Warehouse), ref _warehouse, value);
    }

    private decimal _totalNet;
    public decimal TotalNet
    {
        get => _totalNet;
        set => SetPropertyValue(nameof(TotalNet), ref _totalNet, value);
    }

    private decimal _totalGross;
    public decimal TotalGross
    {
        get => _totalGross;
        set => SetPropertyValue(nameof(TotalGross), ref _totalGross, value);
    }

    private DateTime? _createdAt;
    public DateTime? CreatedAt
    {
        get => _createdAt;
        set => SetPropertyValue(nameof(CreatedAt), ref _createdAt, value);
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

    private string? _accessPin;

    /// <summary>Salted SHA-512 "salt*hash" (LogicPOS CryptographyUtils); plain text in old databases.</summary>
    [Size(255)]
    public string? AccessPin
    {
        get => _accessPin;
        set => SetPropertyValue(nameof(AccessPin), ref _accessPin, value);
    }

    private bool _passwordReset;

    /// <summary>The user must choose a new PIN at the next login.</summary>
    public bool PasswordReset
    {
        get => _passwordReset;
        set => SetPropertyValue(nameof(PasswordReset), ref _passwordReset, value);
    }

    private DateTime? _passwordResetDate;

    public DateTime? PasswordResetDate
    {
        get => _passwordResetDate;
        set => SetPropertyValue(nameof(PasswordResetDate), ref _passwordResetDate, value);
    }

    private WebSysUserProfile? _profile;

    [Persistent("Profile")]
    public WebSysUserProfile? Profile
    {
        get => _profile;
        set => SetPropertyValue(nameof(Profile), ref _profile, value);
    }

    private bool _disabled;
    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

/// <summary>Credit-note line → document it corrects (LogicPOS: SAF-T "References").</summary>
[Persistent("fin_documentfinancedetailreference")]
[DeferredDeletion(false)]
public class WebFinDocumentFinanceDetailReference : XPCustomObject
{
    public WebFinDocumentFinanceDetailReference(Session session) : base(session)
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

    private WebFinDocumentFinanceMaster? _documentMaster;

    /// <summary>The referenced (original) document, not the credit note.</summary>
    [Persistent("DocumentMaster")]
    public WebFinDocumentFinanceMaster? DocumentMaster
    {
        get => _documentMaster;
        set => SetPropertyValue(nameof(DocumentMaster), ref _documentMaster, value);
    }

    private WebFinDocumentFinanceDetail? _documentDetail;

    /// <summary>The credit-note line that carries this reference.</summary>
    [Persistent("DocumentDetail")]
    public WebFinDocumentFinanceDetail? DocumentDetail
    {
        get => _documentDetail;
        set => SetPropertyValue(nameof(DocumentDetail), ref _documentDetail, value);
    }

    private string? _reference;

    [Size(60)]
    public string? Reference
    {
        get => _reference;
        set => SetPropertyValue(nameof(Reference), ref _reference, value);
    }

    private string? _reason;

    [Size(SizeAttribute.Unlimited)]
    public string? Reason
    {
        get => _reason;
        set => SetPropertyValue(nameof(Reason), ref _reason, value);
    }

    private DateTime? _createdAt;
    public DateTime? CreatedAt
    {
        get => _createdAt;
        set => SetPropertyValue(nameof(CreatedAt), ref _createdAt, value);
    }

    private bool _disabled;
    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}
