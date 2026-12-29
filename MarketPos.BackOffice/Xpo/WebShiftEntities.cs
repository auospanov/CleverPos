using DevExpress.Xpo;

namespace MarketPos.BackOffice.Xpo;

// Thin mappings onto LogicPOS work-session tables, so shifts opened on the web are visible to the desktop
// (and vice versa): pos_worksessionperiod (Day → Terminal), pos_worksessionmovement, pos_worksessionperiodtotal.

/// <summary>A till. Web tills are created per LocalAgent device (HardwareId "WEB-…").</summary>
[Persistent("pos_configurationplaceterminal")]
[DeferredDeletion(false)]
public class WebPosTerminal : XPCustomObject
{
    public WebPosTerminal(Session session) : base(session)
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

    [Size(100)]
    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private string? _hardwareId;

    [Size(30)]
    public string? HardwareId
    {
        get => _hardwareId;
        set => SetPropertyValue(nameof(HardwareId), ref _hardwareId, value);
    }

    private DateTime? _createdAt;

    public DateTime? CreatedAt
    {
        get => _createdAt;
        set => SetPropertyValue(nameof(CreatedAt), ref _createdAt, value);
    }

    private DateTime? _updatedAt;

    /// <summary>Touched when a shift opens, so two browsers cannot open two shifts on one till.</summary>
    public DateTime? UpdatedAt
    {
        get => _updatedAt;
        set => SetPropertyValue(nameof(UpdatedAt), ref _updatedAt, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

/// <summary>PeriodType: 0 = Day, 1 = Terminal. SessionStatus: 0 = Open, 1 = Close (LogicPOS enums).</summary>
[Persistent("pos_worksessionperiod")]
[DeferredDeletion(false)]
public class WebPosWorkSessionPeriod : XPCustomObject
{
    public const int TypeDay = 0;
    public const int TypeTerminal = 1;
    public const int StatusOpen = 0;
    public const int StatusClose = 1;

    public WebPosWorkSessionPeriod(Session session) : base(session)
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

    private int _periodType;

    public int PeriodType
    {
        get => _periodType;
        set => SetPropertyValue(nameof(PeriodType), ref _periodType, value);
    }

    private int _sessionStatus;

    public int SessionStatus
    {
        get => _sessionStatus;
        set => SetPropertyValue(nameof(SessionStatus), ref _sessionStatus, value);
    }

    private string _designation = string.Empty;

    [Size(100)]
    public string Designation
    {
        get => _designation;
        set => SetPropertyValue(nameof(Designation), ref _designation, value);
    }

    private DateTime _dateStart;

    public DateTime DateStart
    {
        get => _dateStart;
        set => SetPropertyValue(nameof(DateStart), ref _dateStart, value);
    }

    private DateTime? _dateEnd;

    public DateTime? DateEnd
    {
        get => _dateEnd;
        set => SetPropertyValue(nameof(DateEnd), ref _dateEnd, value);
    }

    private WebPosTerminal? _terminal;

    [Persistent("Terminal")]
    public WebPosTerminal? Terminal
    {
        get => _terminal;
        set => SetPropertyValue(nameof(Terminal), ref _terminal, value);
    }

    private WebPosWorkSessionPeriod? _parent;

    [Persistent("Parent")]
    public WebPosWorkSessionPeriod? Parent
    {
        get => _parent;
        set => SetPropertyValue(nameof(Parent), ref _parent, value);
    }

    private DateTime? _createdAt;

    public DateTime? CreatedAt
    {
        get => _createdAt;
        set => SetPropertyValue(nameof(CreatedAt), ref _createdAt, value);
    }

    private DateTime? _updatedAt;

    /// <summary>Touched by every sale/return in the shift, so closing and selling cannot interleave.</summary>
    public DateTime? UpdatedAt
    {
        get => _updatedAt;
        set => SetPropertyValue(nameof(UpdatedAt), ref _updatedAt, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("pos_worksessionmovementtype")]
[DeferredDeletion(false)]
public class WebPosWorkSessionMovementType : XPCustomObject
{
    public const string CashDrawerOpen = "CASHDRAWER_OPEN";
    public const string CashDrawerClose = "CASHDRAWER_CLOSE";
    public const string CashDrawerIn = "CASHDRAWER_IN";
    public const string CashDrawerOut = "CASHDRAWER_OUT";
    public const string FinanceDocument = "FINANCE_DOCUMENT";

    public WebPosWorkSessionMovementType(Session session) : base(session)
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

    private string _token = string.Empty;

    [Size(100)]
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

    private bool _cashDrawerMovement;

    public bool CashDrawerMovement
    {
        get => _cashDrawerMovement;
        set => SetPropertyValue(nameof(CashDrawerMovement), ref _cashDrawerMovement, value);
    }

    private bool _disabled;

    public bool Disabled
    {
        get => _disabled;
        set => SetPropertyValue(nameof(Disabled), ref _disabled, value);
    }
}

[Persistent("pos_worksessionmovement")]
[DeferredDeletion(false)]
public class WebPosWorkSessionMovement : XPCustomObject
{
    public WebPosWorkSessionMovement(Session session) : base(session)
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

    private DateTime _date;

    public DateTime Date
    {
        get => _date;
        set => SetPropertyValue(nameof(Date), ref _date, value);
    }

    private decimal _movementAmount;

    public decimal MovementAmount
    {
        get => _movementAmount;
        set => SetPropertyValue(nameof(MovementAmount), ref _movementAmount, value);
    }

    private string? _description;

    [Size(255)]
    public string? Description
    {
        get => _description;
        set => SetPropertyValue(nameof(Description), ref _description, value);
    }

    private WebSysUserDetail? _userDetail;

    /// <summary>Cashier who made the movement.</summary>
    [Persistent("UserDetail")]
    public WebSysUserDetail? UserDetail
    {
        get => _userDetail;
        set => SetPropertyValue(nameof(UserDetail), ref _userDetail, value);
    }

    private WebPosTerminal? _terminal;

    [Persistent("Terminal")]
    public WebPosTerminal? Terminal
    {
        get => _terminal;
        set => SetPropertyValue(nameof(Terminal), ref _terminal, value);
    }

    private WebFinDocumentFinanceMaster? _documentFinanceMaster;

    [Persistent("DocumentFinanceMaster")]
    public WebFinDocumentFinanceMaster? DocumentFinanceMaster
    {
        get => _documentFinanceMaster;
        set => SetPropertyValue(nameof(DocumentFinanceMaster), ref _documentFinanceMaster, value);
    }

    private WebFinDocumentFinanceType? _documentFinanceType;

    [Persistent("DocumentFinanceType")]
    public WebFinDocumentFinanceType? DocumentFinanceType
    {
        get => _documentFinanceType;
        set => SetPropertyValue(nameof(DocumentFinanceType), ref _documentFinanceType, value);
    }

    private WebFinConfigurationPaymentMethod? _paymentMethod;

    [Persistent("PaymentMethod")]
    public WebFinConfigurationPaymentMethod? PaymentMethod
    {
        get => _paymentMethod;
        set => SetPropertyValue(nameof(PaymentMethod), ref _paymentMethod, value);
    }

    private WebPosWorkSessionPeriod? _workSessionPeriod;

    [Persistent("WorkSessionPeriod")]
    public WebPosWorkSessionPeriod? WorkSessionPeriod
    {
        get => _workSessionPeriod;
        set => SetPropertyValue(nameof(WorkSessionPeriod), ref _workSessionPeriod, value);
    }

    private WebPosWorkSessionMovementType? _movementType;

    [Persistent("WorkSessionMovementType")]
    public WebPosWorkSessionMovementType? WorkSessionMovementType
    {
        get => _movementType;
        set => SetPropertyValue(nameof(WorkSessionMovementType), ref _movementType, value);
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

[Persistent("pos_worksessionperiodtotal")]
[DeferredDeletion(false)]
public class WebPosWorkSessionPeriodTotal : XPCustomObject
{
    public WebPosWorkSessionPeriodTotal(Session session) : base(session)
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

    private WebFinConfigurationPaymentMethod? _paymentMethod;

    [Persistent("PaymentMethod")]
    public WebFinConfigurationPaymentMethod? PaymentMethod
    {
        get => _paymentMethod;
        set => SetPropertyValue(nameof(PaymentMethod), ref _paymentMethod, value);
    }

    private decimal _total;

    public decimal Total
    {
        get => _total;
        set => SetPropertyValue(nameof(Total), ref _total, value);
    }

    private WebPosWorkSessionPeriod? _period;

    [Persistent("Period")]
    public WebPosWorkSessionPeriod? Period
    {
        get => _period;
        set => SetPropertyValue(nameof(Period), ref _period, value);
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
