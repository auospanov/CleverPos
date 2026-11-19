using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface IStockAppService
{
    IReadOnlyList<WarehouseListItem> ListWarehouses();
    IReadOnlyList<StockListItem> ListStock(Guid? warehouseOid, string? query, int take = 200);
}

public sealed class StockAppService : IStockAppService
{
    private readonly ScopedXpoSession _xpo;

    public StockAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public IReadOnlyList<WarehouseListItem> ListWarehouses()
    {
        return _xpo.Session.Query<WebFinWarehouse>()
            .Where(w => !w.Disabled)
            .OrderBy(w => w.Code)
            .Select(w => new WarehouseListItem(w.Oid, w.Code, w.Designation, w.IsDefault))
            .ToList();
    }

    public IReadOnlyList<StockListItem> ListStock(Guid? warehouseOid, string? query, int take = 200)
    {
        Session session = _xpo.Session;
        IQueryable<WebFinArticleWarehouse> q = session.Query<WebFinArticleWarehouse>()
            .Where(s => !s.Disabled && s.Article != null && s.Warehouse != null);

        if (warehouseOid.HasValue && warehouseOid.Value != Guid.Empty)
        {
            Guid wid = warehouseOid.Value;
            q = q.Where(s => s.Warehouse!.Oid == wid);
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(s =>
                s.Article!.Code.Contains(term) ||
                s.Article.Designation.Contains(term));
        }

        return q.OrderBy(s => s.Warehouse!.Code)
            .ThenBy(s => s.Article!.Code)
            .Take(take)
            .Select(s => new StockListItem(
                s.Oid,
                s.Warehouse!.Oid,
                s.Warehouse.Code,
                s.Warehouse.Designation,
                s.Article!.Oid,
                s.Article.Code,
                s.Article.Designation,
                s.Quantity))
            .ToList();
    }
}
