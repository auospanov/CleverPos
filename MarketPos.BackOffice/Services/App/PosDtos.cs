namespace MarketPos.BackOffice.Services.App;

public sealed record ArticleListItem(
    Guid Oid,
    string Code,
    string Designation,
    string BarCode,
    decimal Price1,
    decimal Accounting,
    bool Disabled);

public sealed class ArticleEditDto
{
    public Guid? Oid { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Designation { get; set; } = string.Empty;
    public string BarCode { get; set; } = string.Empty;
    public decimal Price1 { get; set; }
    public bool Disabled { get; set; }
}

public sealed record CustomerListItem(
    Guid Oid,
    uint Code,
    string CodeInternal,
    string NameDisplay,
    bool NameMayBeEncrypted);

public sealed record WarehouseListItem(
    Guid Oid,
    string Code,
    string Designation,
    bool IsDefault);

public sealed record StockListItem(
    Guid Oid,
    Guid WarehouseOid,
    string WarehouseCode,
    string WarehouseName,
    Guid ArticleOid,
    string ArticleCode,
    string ArticleName,
    decimal Quantity);

public sealed record DocumentListItem(
    Guid Oid,
    DateTime Date,
    string DocumentNumber,
    string DocumentType,
    string Status,
    string EntityName,
    decimal TotalFinal,
    bool Payed);

public sealed record DocumentDetailLine(
    uint Ord,
    string Code,
    string Designation,
    decimal Quantity,
    decimal Price,
    decimal Vat,
    decimal TotalDiscount,
    decimal TotalFinal);

public sealed record DocumentDetailDto(
    Guid Oid,
    DateTime Date,
    string DocumentNumber,
    string DocumentType,
    string Status,
    string EntityName,
    string EntityFiscalNumber,
    decimal TotalNet,
    decimal TotalTax,
    decimal TotalDiscount,
    decimal TotalFinal,
    bool Payed,
    IReadOnlyList<DocumentDetailLine> Lines);

public sealed record UserListItem(
    Guid Oid,
    uint Code,
    string CodeInternal,
    string NameDisplay,
    bool Disabled,
    bool NameMayBeEncrypted);
