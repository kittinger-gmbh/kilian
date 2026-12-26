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

    /// <summary>
    /// The finalized movements that refuse the article's deletion (<c>hasStockMovements</c>), each counted once: those with a ledger row of
    /// the article, and the sale movements with a line of it. A sale has no ledger row for a commission article, or for a summed count of 0,
    /// but its sale lines still refer to the article (feature 017, FR-013).
    /// </summary>
    public static Task<int> CountForArticle(KilianDbContext db, Guid articleId, CancellationToken cancellationToken) =>
        db.StockEntries.AsNoTracking()
            .Where(e => e.ArticleId == articleId)
            .Select(e => e.MovementId)
            .Union(db.StockMovementLines.AsNoTracking()
                .Where(l => l.ArticleId == articleId && db.StockMovements.Any(
                    m => m.Id == l.MovementId && m.Status == MovementStatus.Finalized && m.Type == MovementType.Sale))
                .Select(l => l.MovementId))
            .CountAsync(cancellationToken);

    public static Task<int> CountForReason(KilianDbContext db, Guid reasonId, CancellationToken cancellationToken) =>
        db.StockMovements.AsNoTracking().CountAsync(m => m.ReasonId == reasonId, cancellationToken);
}
