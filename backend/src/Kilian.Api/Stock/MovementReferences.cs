using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// Counts the movements that refer to a stock location or a movement reason, for the <c>inUse</c> refusals (FR-006, FR-008).
/// A location is referred to by the movement's source and destination, its delivery locations, its line locations, its line
/// counts and its ledger rows; a reason by the movement's reason.
/// </summary>
public static class MovementReferences
{
    public static Task<int> CountForLocation(KilianDbContext db, Guid locationId, CancellationToken cancellationToken) =>
        db.StockMovements.AsNoTracking().CountAsync(m =>
            m.SourceLocationId == locationId
            || m.DestinationLocationId == locationId
            || m.Locations.Any(l => l.LocationId == locationId)
            || m.Lines.Any(l => l.LocationId == locationId || l.Counts.Any(c => c.LocationId == locationId))
            || db.StockEntries.Any(e => e.MovementId == m.Id && e.LocationId == locationId),
            cancellationToken);

    public static Task<int> CountForReason(KilianDbContext db, Guid reasonId, CancellationToken cancellationToken) =>
        db.StockMovements.AsNoTracking().CountAsync(m => m.ReasonId == reasonId, cancellationToken);
}
