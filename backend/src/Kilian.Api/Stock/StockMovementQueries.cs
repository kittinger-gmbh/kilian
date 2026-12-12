using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>The reads of the movement writes and endpoints: children, names, the open count, the revert lookups.</summary>
internal static class StockMovementQueries
{
    /// <summary>Loads the lines (with counts) and the delivery locations of a locked movement into the tracker.</summary>
    internal static async Task LoadChildren(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        await db.StockMovementLocations.Where(l => l.MovementId == id).LoadAsync(cancellationToken);
        await db.StockMovementLines.Where(l => l.MovementId == id).Include(l => l.Counts).LoadAsync(cancellationToken);
    }

    internal static async Task<OpenMovementCount> OpenCountAsync(KilianDbContext db, CancellationToken cancellationToken) =>
        new(await db.StockMovements.AsNoTracking().CountAsync(m => m.Status == MovementStatus.Draft, cancellationToken));

    /// <summary>The revert draft or the revert of a movement, if there is one.</summary>
    internal static async Task<MovementRef?> ExistingRevertAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var row = await db.StockMovements.AsNoTracking().Where(m => m.RevertsMovementId == id)
            .Select(m => new { m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt }).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : MovementRef.Of(row.Id, row.Type, row.Status, row.CreatedAt, row.EffectiveAt, null);
    }

    /// <summary>The current stock per (article, location) of the ledger rows, in one grouped query.</summary>
    internal static async Task<Dictionary<(Guid ArticleId, Guid LocationId), decimal>> CurrentStockAsync(
        KilianDbContext db,
        IReadOnlyList<StockEntry> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var articleIds = entries.Select(e => e.ArticleId).Distinct().ToList();
        var locationIds = entries.Select(e => e.LocationId).Distinct().ToList();
        var sums = await db.StockEntries.AsNoTracking()
            .Where(e => articleIds.Contains(e.ArticleId) && locationIds.Contains(e.LocationId))
            .GroupBy(e => new { e.ArticleId, e.LocationId })
            .Select(g => new { g.Key.ArticleId, g.Key.LocationId, Total = g.Sum(e => e.Delta) })
            .ToListAsync(cancellationToken);
        return sums.ToDictionary(s => (s.ArticleId, s.LocationId), s => s.Total);
    }

    /// <summary>Every location a stored movement refers to: delivery locations, transfer source and destination, line locations.</summary>
    internal static IEnumerable<Guid?> MovementLocationIds(StockMovement movement) =>
        movement.Locations.Select(l => (Guid?)l.LocationId)
            .Append(movement.SourceLocationId)
            .Append(movement.DestinationLocationId)
            .Concat(movement.Lines.Select(l => l.LocationId));

    internal static async Task<MovementNames> LoadNames(
        KilianDbContext db,
        IEnumerable<Guid?> vendorIds,
        IEnumerable<Guid?> locationIds,
        IEnumerable<Guid?> reasonIds,
        CancellationToken cancellationToken)
    {
        var vendors = vendorIds.OfType<Guid>().Distinct().ToList();
        var locations = locationIds.OfType<Guid>().Distinct().ToList();
        var reasons = reasonIds.OfType<Guid>().Distinct().ToList();
        var names = new MovementNames();
        foreach (var vendor in await db.Vendors.AsNoTracking().Where(v => vendors.Contains(v.Id)).Select(v => new { v.Id, v.Name }).ToListAsync(cancellationToken))
        {
            names.Vendors[vendor.Id] = vendor.Name;
        }

        foreach (var location in await db.StockLocations.AsNoTracking().Where(l => locations.Contains(l.Id)).Select(l => new { l.Id, l.Name }).ToListAsync(cancellationToken))
        {
            names.Locations[location.Id] = location.Name;
        }

        foreach (var reason in await db.MovementReasons.AsNoTracking().Where(r => reasons.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
        {
            names.Reasons[reason.Id] = reason.Name;
        }

        return names;
    }
}
