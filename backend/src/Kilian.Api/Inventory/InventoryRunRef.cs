using Kilian.Api.Data;
using Kilian.Api.Stock;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>The <c>InventoryRunRef</c> schema: a run named "Inventur {Lagerort} zum {dd.MM.yyyy}".</summary>
public sealed record InventoryRunRef(Guid Id, LocationRef Location, DateOnly InventoryDate)
{
    /// <summary>The refs of the given runs by run id, in one query; unknown and <c>null</c> ids are skipped.</summary>
    public static async Task<Dictionary<Guid, InventoryRunRef>> LoadAsync(KilianDbContext db, IEnumerable<Guid?> runIds, CancellationToken cancellationToken)
    {
        var ids = runIds.OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        return await db.InventoryRuns.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Join(db.StockLocations, r => r.LocationId, l => l.Id, (r, l) => new { r.Id, r.InventoryDate, l.Name, l.IsActive, LocationId = l.Id })
            .ToDictionaryAsync(r => r.Id, r => new InventoryRunRef(r.Id, new LocationRef(r.LocationId, r.Name, r.IsActive), r.InventoryDate), cancellationToken);
    }
}
