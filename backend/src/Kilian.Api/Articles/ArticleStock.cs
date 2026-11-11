using Kilian.Api.Data;
using Kilian.Api.Stock;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Articles;

/// <summary>One location of an article's stock: the location and the quantity there (never 0).</summary>
public sealed record ArticleStockLocation(LocationRef Location, decimal Quantity);

/// <summary>The stock block of <c>ArticleDetails</c>: the total over all locations and the locations with stock other than 0, by name.</summary>
public sealed record ArticleStockDetails(decimal Total, IReadOnlyList<ArticleStockLocation> Locations);

/// <summary>
/// Stock read from the ledger (research R5): the sum of <c>StockEntries.Delta</c> per article, per article and location. Drafts have no
/// entries and count for nothing. Every read uses the indexed view <c>ArticleLocationStock</c>, which holds the sum per article and location.
/// </summary>
public static class ArticleStock
{
    /// <summary>The totals of the given articles; an article without entries is absent from the result (read it as 0).</summary>
    public static Task<Dictionary<Guid, decimal>> TotalsAsync(KilianDbContext db, IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
    {
        if (articleIds.Count == 0)
        {
            return Task.FromResult(new Dictionary<Guid, decimal>());
        }

        return db.ArticleLocationStocks
            .Where(s => articleIds.Contains(s.ArticleId))
            .GroupBy(s => s.ArticleId)
            .Select(g => new { Id = g.Key, Sum = g.Sum(s => s.Quantity) })
            .ToDictionaryAsync(x => x.Id, x => x.Sum, cancellationToken);
    }

    /// <summary>The stock of the given articles at one location; an article without entries there is absent from the result.</summary>
    public static Task<Dictionary<Guid, decimal>> AtLocationAsync(
        KilianDbContext db,
        IReadOnlyCollection<Guid> articleIds,
        Guid locationId,
        CancellationToken cancellationToken)
    {
        if (articleIds.Count == 0)
        {
            return Task.FromResult(new Dictionary<Guid, decimal>());
        }

        return db.ArticleLocationStocks
            .Where(s => articleIds.Contains(s.ArticleId) && s.LocationId == locationId)
            .ToDictionaryAsync(s => s.ArticleId, s => s.Quantity, cancellationToken);
    }

    /// <summary>The total and the non-zero locations of one article (two queries: the sums, then the names of the locations that have stock).</summary>
    public static async Task<ArticleStockDetails> DetailsAsync(KilianDbContext db, Guid articleId, CancellationToken cancellationToken)
    {
        var sums = await db.ArticleLocationStocks
            .Where(s => s.ArticleId == articleId)
            .Select(s => new { s.LocationId, Sum = s.Quantity })
            .ToListAsync(cancellationToken);

        var withStock = sums.Where(s => s.Sum != 0).ToList();
        var names = withStock.Count == 0
            ? new Dictionary<Guid, LocationRef>()
            : await db.StockLocations.AsNoTracking()
                .Where(l => withStock.Select(s => s.LocationId).Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => new LocationRef(l.Id, l.Name, l.IsActive), cancellationToken);

        var locations = withStock
            .Select(s => new ArticleStockLocation(names[s.LocationId], s.Sum))
            .OrderBy(l => l.Location.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ArticleStockDetails(sums.Sum(s => s.Sum), locations);
    }
}
