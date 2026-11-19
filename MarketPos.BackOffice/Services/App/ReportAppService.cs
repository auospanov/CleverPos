using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface IReportAppService
{
    SalesSummaryDto GetSalesSummary(DateTime fromDate, DateTime toDateInclusive);
}

public sealed record SalesDayRow(DateTime Day, int DocumentCount, decimal TotalFinal, int CancelledCount);

public sealed class SalesSummaryDto
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public int DocumentCount { get; init; }
    public int CancelledCount { get; init; }
    public decimal TotalFinal { get; init; }
    public IReadOnlyList<SalesDayRow> ByDay { get; init; } = Array.Empty<SalesDayRow>();
}

public sealed class ReportAppService : IReportAppService
{
    private readonly ScopedXpoSession _xpo;

    public ReportAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public SalesSummaryDto GetSalesSummary(DateTime fromDate, DateTime toDateInclusive)
    {
        DateTime from = fromDate.Date;
        DateTime toExclusive = toDateInclusive.Date.AddDays(1);

        Session session = _xpo.Session;
        List<WebFinDocumentFinanceMaster> docs = session.Query<WebFinDocumentFinanceMaster>()
            .Where(d => !d.Disabled && d.Date >= from && d.Date < toExclusive)
            .ToList();

        int cancelled = docs.Count(d => string.Equals(d.DocumentStatusStatus, "A", StringComparison.OrdinalIgnoreCase));
        List<WebFinDocumentFinanceMaster> active = docs
            .Where(d => !string.Equals(d.DocumentStatusStatus, "A", StringComparison.OrdinalIgnoreCase))
            .ToList();

        List<SalesDayRow> byDay = active
            .GroupBy(d => d.Date.Date)
            .OrderBy(g => g.Key)
            .Select(g => new SalesDayRow(
                g.Key,
                g.Count(),
                g.Sum(x => x.TotalFinal),
                docs.Count(d => d.Date.Date == g.Key &&
                    string.Equals(d.DocumentStatusStatus, "A", StringComparison.OrdinalIgnoreCase))))
            .ToList();

        return new SalesSummaryDto
        {
            From = from,
            To = toDateInclusive.Date,
            DocumentCount = active.Count,
            CancelledCount = cancelled,
            TotalFinal = active.Sum(d => d.TotalFinal),
            ByDay = byDay
        };
    }
}
