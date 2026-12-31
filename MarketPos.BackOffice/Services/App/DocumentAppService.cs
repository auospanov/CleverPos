using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface IDocumentAppService
{
    IReadOnlyList<DocumentListItem> Search(string? query, int take = 100);
    DocumentDetailDto? Get(Guid oid);
}

public sealed class DocumentAppService : IDocumentAppService
{
    private readonly ScopedXpoSession _xpo;

    public DocumentAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public IReadOnlyList<DocumentListItem> Search(string? query, int take = 100)
    {
        Session session = _xpo.Session;
        IQueryable<WebFinDocumentFinanceMaster> q = session.Query<WebFinDocumentFinanceMaster>()
            .Where(d => !d.Disabled);

        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(d =>
                d.DocumentNumber.Contains(term) ||
                d.EntityName.Contains(term) ||
                d.EntityFiscalNumber.Contains(term));
        }

        return q.OrderByDescending(d => d.Date)
            .ThenByDescending(d => d.DocumentNumber)
            .Take(take)
            .Select(d => new DocumentListItem(
                d.Oid,
                d.Date,
                d.DocumentNumber ?? string.Empty,
                d.DocumentType != null
                    ? (string.IsNullOrEmpty(d.DocumentType.Acronym) ? d.DocumentType.Designation : d.DocumentType.Acronym)
                    : string.Empty,
                d.DocumentStatusStatus ?? string.Empty,
                d.EntityName ?? string.Empty,
                d.TotalFinal,
                d.Payed))
            .ToList();
    }

    public DocumentDetailDto? Get(Guid oid)
    {
        Session session = _xpo.Session;
        WebFinDocumentFinanceMaster? d = session.GetObjectByKey<WebFinDocumentFinanceMaster>(oid);
        if (d == null || d.Disabled)
        {
            return null;
        }

        List<DocumentDetailLine> lines = session.Query<WebFinDocumentFinanceDetail>()
            .Where(l => !l.Disabled && l.DocumentMaster != null && l.DocumentMaster.Oid == oid)
            .OrderBy(l => l.Ord)
            .Select(l => new DocumentDetailLine(
                l.Ord,
                l.Code ?? string.Empty,
                l.Designation ?? string.Empty,
                l.Quantity,
                l.Price,
                l.Vat,
                l.TotalDiscount,
                l.TotalFinal))
            .ToList();

        string typeName = d.DocumentType == null
            ? string.Empty
            : string.IsNullOrEmpty(d.DocumentType.Acronym)
                ? d.DocumentType.Designation
                : $"{d.DocumentType.Acronym} — {d.DocumentType.Designation}";

        return new DocumentDetailDto(
            d.Oid,
            d.Date,
            d.DocumentNumber ?? string.Empty,
            typeName,
            d.DocumentStatusStatus ?? string.Empty,
            d.EntityName ?? string.Empty,
            d.EntityFiscalNumber ?? string.Empty,
            d.TotalNet,
            d.TotalTax,
            d.TotalDiscount,
            d.TotalFinal,
            d.Payed,
            lines);
    }
}
