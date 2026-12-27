using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Articles;

/// <summary>The read models of articles: the paged list with its filter and order (feature 008), and the details with their ETag.</summary>
internal static class ArticleQueries
{
    /// <summary>One page of the list for the criteria of <c>listArticles</c>; a page beyond the last one is the last page.</summary>
    public static async Task<ArticlePage> PageAsync(KilianDbContext db, ArticleCriteria criteria, CancellationToken cancellationToken)
    {
        var matches = Filter(db, db.Articles.AsNoTracking(), criteria);
        var matchCount = await matches.CountAsync(cancellationToken);
        var totalCount = await db.Articles.CountAsync(cancellationToken);
        var page = Math.Min(criteria.Page, ArticlePage.PageCountOf(matchCount));

        // The page is cut from the ids alone, so the order (a stock sum, a vendor or category name) is computed without reading every
        // matching article row; then the page's articles come with vendor and category (with the parent for the display name) in one
        // query, put back in that order.
        var pageIds = await matches
            .OrderedBy(db, criteria)
            .Skip((page - 1) * ArticlePage.Size)
            .Take(ArticlePage.Size)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        var byId = await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent)
            .Where(a => pageIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var articles = pageIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();

        // The stock of the page's articles: one grouped query for the totals, one more for the chosen location.
        var ids = articles.Select(a => a.Id).ToList();
        var totals = await ArticleStock.TotalsAsync(db, ids, cancellationToken);
        var atLocation = criteria.StockLocationId is { } locationId
            ? await ArticleStock.AtLocationAsync(db, ids, locationId, cancellationToken)
            : null;
        var items = articles
            .Select(a => ArticleResponse.From(a, totals.GetValueOrDefault(a.Id), atLocation?.GetValueOrDefault(a.Id)))
            .ToList();

        return ArticlePage.Of(items, page, matchCount, totalCount);
    }

    /// <summary>The details of one article with its stock, history stamps and ETag; <c>null</c> when the article does not exist.</summary>
    public static async Task<ArticleDetails?> FindDetailsAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var article = await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent)
            .Include(a => a.Eans)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        return article is null ? null : await DetailsOfAsync(db, article, cancellationToken);
    }

    /// <summary>The details of a loaded article (vendor, category with parent and EANs loaded): stock, history stamps and ETag.</summary>
    public static async Task<ArticleDetails> DetailsOfAsync(KilianDbContext db, Article article, CancellationToken cancellationToken)
    {
        // Articles are maintained by Users and Admins alike, so both see who changed them (spec assumption).
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Article, article.Id, showActor: true, cancellationToken);
        var stock = await ArticleStock.DetailsAsync(db, article.Id, cancellationToken);
        return ArticleDetails.From(ArticleResponse.From(article, stock.Total), article.Valuation, ArticleEanResponse.InOrder(article.Eans), created, lastChanged, stock);
    }

    /// <summary>
    /// The order of the list (feature 008, research R2, R3): the chosen column, then the default order (name, id) so that equal values page stably. The
    /// column comes from a closed set and every expression is fixed; nothing of the query string reaches the SQL text.
    /// </summary>
    private static IOrderedQueryable<Article> OrderedBy(this IQueryable<Article> articles, KilianDbContext db, ArticleCriteria criteria)
    {
        var descending = criteria.Direction == SortDirection.Desc;
        IOrderedQueryable<Article> Ordered<TKey>(System.Linq.Expressions.Expression<Func<Article, TKey>> key) =>
            descending ? articles.OrderByDescending(key) : articles.OrderBy(key);
        IOrderedQueryable<Article> Then<TKey>(IOrderedQueryable<Article> ordered, System.Linq.Expressions.Expression<Func<Article, TKey>> key) =>
            descending ? ordered.ThenByDescending(key) : ordered.ThenBy(key);

        IOrderedQueryable<Article> chosen;
        switch (criteria.Sort)
        {
            case ArticleSortKey.Vendor:
                chosen = Ordered(a => a.Vendor!.Name);
                break;
            case ArticleSortKey.Category:
                // The display name is "Parent | Child": the parent (or the category itself) first, then the child.
                chosen = Then(Ordered(a => a.Category!.Parent != null ? a.Category.Parent.Name : a.Category.Name), a => a.Category!.Parent != null ? a.Category.Name : "");
                break;
            case ArticleSortKey.SellingPrice:
                // Articles without a price come last in both directions (FR-012); SQL Server alone would put NULL first ascending.
                chosen = Then(articles.OrderBy(a => a.SellingPrice == null), a => a.SellingPrice);
                break;
            case ArticleSortKey.Stock:
                chosen = Ordered(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => (decimal?)s.Quantity) ?? 0m);
                break;
            default:
                // Name is the default order itself: only the direction applies, ties fall back to the id in the same direction.
                return criteria.Sort == ArticleSortKey.Name && descending
                    ? articles.OrderByDescending(a => a.Name).ThenBy(a => a.Id)
                    : articles.OrderBy(a => a.Name).ThenBy(a => a.Id);
        }

        return chosen.ThenBy(a => a.Name).ThenBy(a => a.Id);
    }

    /// <summary>The criteria as one AND-combined filter that translates to SQL (research R4); EAN and stock conditions are subqueries.</summary>
    private static IQueryable<Article> Filter(KilianDbContext db, IQueryable<Article> articles, ArticleCriteria criteria)
    {
        if (criteria.Search is { } search)
        {
            // Spaces and hyphens are typing aids in a scanned or copied EAN; only a pure digit string can match an EAN.
            var digits = search.Replace(" ", "").Replace("-", "");
            if (digits.Length == 13 && digits.All(char.IsAsciiDigit))
            {
                // A complete EAN is one seek on the primary key. A name holding the same 13 digits is not worth the name scan (SC-003).
                articles = articles.Where(a => a.Eans.Any(e => e.Ean == digits));
            }
            else if (digits.Length > 0 && digits.All(char.IsAsciiDigit))
            {
                articles = articles.Where(a => a.Name.Contains(search) || a.Eans.Any(e => e.Ean.Contains(digits)));
            }
            else
            {
                articles = articles.Where(a => a.Name.Contains(search));
            }
        }

        if (criteria.ManufacturerNumber is { } manufacturerNumber)
        {
            articles = articles.Where(a => a.ManufacturerNumber != null && a.ManufacturerNumber.Contains(manufacturerNumber));
        }

        foreach (var word in criteria.NameWords)
        {
            var part = word;
            articles = articles.Where(a => a.Name.Contains(part));
        }

        if (criteria.VendorId is { } vendorId)
        {
            articles = articles.Where(a => a.VendorId == vendorId);
        }

        if (criteria.CategoryId is { } categoryId)
        {
            // A parent category includes its subcategories.
            articles = articles.Where(a => a.CategoryId == categoryId || a.Category!.ParentId == categoryId);
        }

        if (criteria.SellingPriceFrom is { } from)
        {
            articles = articles.Where(a => a.SellingPrice >= from);
        }

        if (criteria.SellingPriceTo is { } to)
        {
            articles = articles.Where(a => a.SellingPrice <= to);
        }

        if (criteria.BuyingPriceFrom is { } buyingFrom)
        {
            articles = articles.Where(a => a.BuyingPrice >= buyingFrom);
        }

        if (criteria.BuyingPriceTo is { } buyingTo)
        {
            articles = articles.Where(a => a.BuyingPrice <= buyingTo);
        }

        if (criteria.Ean is { } ean)
        {
            // Validated to digits and "?" only, so the pattern carries no LIKE wildcard of its own; each "?" is one digit (LIKE "_").
            var like = "%" + ean.Replace('?', '_') + "%";
            articles = articles.Where(a => a.Eans.Any(e => EF.Functions.Like(e.Ean, like)));
        }

        // Commission articles have no stock (feature 017, FR-018): every stock filter other than "all" leaves them out.
        if (criteria.Stock != ArticleStockFilter.All)
        {
            var commissionCategories = db.Categories.Where(CommissionCategory.IsCommissionExpression).Select(c => c.Id);
            articles = articles.Where(a => !commissionCategories.Contains(a.CategoryId));
        }

        // Stock is the ledger sum (research R5), read from the indexed view ArticleLocationStock: the total for the stock criterion, the sum
        // at the location for stockLocationId.
        articles = criteria.Stock switch
        {
            ArticleStockFilter.InStock => articles.Where(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => s.Quantity) > 0),
            ArticleStockFilter.NoStock => articles.Where(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => s.Quantity) == 0),
            ArticleStockFilter.Negative => articles.Where(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => s.Quantity) < 0),
            _ => articles,
        };

        if (criteria.StockLocationId is { } location)
        {
            articles = articles.Where(a => db.ArticleLocationStocks.Any(s => s.ArticleId == a.Id && s.LocationId == location && s.Quantity > 0));
        }

        return criteria.Status switch
        {
            ArticleStatusFilter.Active => articles.Where(a => a.IsActive),
            ArticleStatusFilter.Inactive => articles.Where(a => !a.IsActive),
            _ => articles,
        };
    }
}
