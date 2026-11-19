using DevExpress.Xpo;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

public interface IArticleAppService
{
    IReadOnlyList<ArticleListItem> Search(string? query, bool includeDisabled = false, int take = 100);
    ArticleEditDto? GetForEdit(Guid oid);
    (bool Ok, string Message, Guid? Oid) Save(ArticleEditDto dto);
    (bool Ok, string Message) SetDisabled(Guid oid, bool disabled);
}

public sealed class ArticleAppService : IArticleAppService
{
    private readonly ScopedXpoSession _xpo;

    public ArticleAppService(ScopedXpoSession xpo)
    {
        _xpo = xpo;
    }

    public IReadOnlyList<ArticleListItem> Search(string? query, bool includeDisabled = false, int take = 100)
    {
        Session session = _xpo.Session;
        IQueryable<WebFinArticle> q = session.Query<WebFinArticle>();
        if (!includeDisabled)
        {
            q = q.Where(a => !a.Disabled);
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(a =>
                a.Code.Contains(term) ||
                a.Designation.Contains(term) ||
                (a.BarCode != null && a.BarCode.Contains(term)));
        }

        return q.OrderBy(a => a.Code)
            .Take(take)
            .Select(a => new ArticleListItem(
                a.Oid,
                a.Code,
                a.Designation,
                a.BarCode ?? string.Empty,
                a.Price1,
                a.Accounting,
                a.Disabled))
            .ToList();
    }

    public ArticleEditDto? GetForEdit(Guid oid)
    {
        WebFinArticle? a = _xpo.Session.GetObjectByKey<WebFinArticle>(oid);
        if (a == null)
        {
            return null;
        }

        return new ArticleEditDto
        {
            Oid = a.Oid,
            Code = a.Code ?? string.Empty,
            Designation = a.Designation ?? string.Empty,
            BarCode = a.BarCode ?? string.Empty,
            Price1 = a.Price1,
            Disabled = a.Disabled
        };
    }

    public (bool Ok, string Message, Guid? Oid) Save(ArticleEditDto dto)
    {
        if (dto == null)
        {
            return (false, "Empty payload.", null);
        }

        string code = (dto.Code ?? string.Empty).Trim();
        string designation = (dto.Designation ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(designation))
        {
            return (false, "Code and Designation are required.", null);
        }

        string? barCode = string.IsNullOrWhiteSpace(dto.BarCode) ? null : dto.BarCode.Trim();
        Session session = _xpo.Session;

        bool codeTaken = session.Query<WebFinArticle>()
            .Any(a => a.Code == code && (!dto.Oid.HasValue || a.Oid != dto.Oid.Value));
        if (codeTaken)
        {
            return (false, $"Code '{code}' already exists.", null);
        }

        bool nameTaken = session.Query<WebFinArticle>()
            .Any(a => a.Designation == designation && (!dto.Oid.HasValue || a.Oid != dto.Oid.Value));
        if (nameTaken)
        {
            return (false, $"Designation '{designation}' already exists.", null);
        }

        if (barCode != null)
        {
            bool barTaken = session.Query<WebFinArticle>()
                .Any(a => a.BarCode == barCode && (!dto.Oid.HasValue || a.Oid != dto.Oid.Value));
            if (barTaken)
            {
                return (false, $"BarCode '{barCode}' already exists.", null);
            }
        }

        try
        {
            WebFinArticle article;
            if (dto.Oid.HasValue && dto.Oid.Value != Guid.Empty)
            {
                article = session.GetObjectByKey<WebFinArticle>(dto.Oid.Value)
                    ?? throw new InvalidOperationException("Article not found.");
            }
            else
            {
                article = new WebFinArticle(session)
                {
                    Oid = Guid.NewGuid(),
                    Accounting = 0m
                };
            }

            article.Code = code;
            article.Designation = designation;
            article.BarCode = barCode;
            article.Price1 = dto.Price1;
            article.Disabled = dto.Disabled;
            session.Save(article);
            return (true, "Saved.", article.Oid);
        }
        catch (Exception ex)
        {
            return (false, ex.InnerException?.Message ?? ex.Message, null);
        }
    }

    public (bool Ok, string Message) SetDisabled(Guid oid, bool disabled)
    {
        WebFinArticle? article = _xpo.Session.GetObjectByKey<WebFinArticle>(oid);
        if (article == null)
        {
            return (false, "Article not found.");
        }

        article.Disabled = disabled;
        _xpo.Session.Save(article);
        return (true, disabled ? "Disabled." : "Enabled.");
    }
}
