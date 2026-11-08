using Kilian.Api.Data;
using Kilian.Api.Stock;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>The aggregates of the run list and the run details, read in one grouped query per request (no round trip per run).</summary>
internal static class InventoryQuery
{
    /// <summary>The totals of the given runs by run id; a run without entries has no key (use <see cref="InventoryTotals.None"/>).</summary>
    public static async Task<Dictionary<Guid, InventoryTotals>> TotalsAsync(KilianDbContext db, IEnumerable<Guid> runIds, CancellationToken cancellationToken)
    {
        var ids = runIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.InventoryEntries.AsNoTracking()
            .Where(e => ids.Contains(e.RunId))
            .GroupBy(e => e.RunId)
            .Select(g => new
            {
                RunId = g.Key,
                Articles = g.Select(e => e.ArticleId).Distinct().Count(),
                Entries = g.Count(),
                Value = g.Sum(e => e.Quantity * e.Valuation),
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            r => r.RunId,
            r => new InventoryTotals(r.Articles, r.Entries, decimal.Round(r.Value, 2, MidpointRounding.AwayFromZero)));
    }

    public static async Task<LocationRef> LocationAsync(KilianDbContext db, Guid locationId, CancellationToken cancellationToken) =>
        await db.StockLocations.AsNoTracking()
            .Where(l => l.Id == locationId)
            .Select(l => new LocationRef(l.Id, l.Name, l.IsActive))
            .FirstAsync(cancellationToken);
}
