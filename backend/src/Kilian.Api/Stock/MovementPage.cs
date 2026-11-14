using System.Text.Json.Serialization;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Inventory;
using Kilian.Api.MovementReasons;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>The <c>StockMovementListItem</c> schema: one row of the movement list (research R11).</summary>
public sealed record StockMovementListItem(
    Guid Id,
    string Type,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset Date,
    ReasonRef? Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VendorRef? Vendor,
    IReadOnlyList<LocationRef> Sources,
    IReadOnlyList<LocationRef> Destinations,
    decimal TotalQuantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MovementRef? RevertedBy,
    DateTimeOffset? EffectiveAt,
    InventoryRunRef? InventoryRun,
    RegisterTransactionLink? RegisterTransaction,
    string Etag);

/// <summary>The finalized section of the list: one page of at most 50 movements (<see cref="PageCount"/> is at least 1).</summary>
public sealed record FinalizedMovementPage(
    IReadOnlyList<StockMovementListItem> Items,
    int Page,
    int PageSize,
    int PageCount,
    int MatchCount)
{
    /// <summary>Movements per page.</summary>
    public const int Size = 50;

    public static int PageCountOf(int matchCount) => Math.Max(1, (matchCount + Size - 1) / Size);
}

/// <summary>The <c>StockMovementList</c> schema: the open drafts and one page of the finalized movements.</summary>
public sealed record StockMovementList(IReadOnlyList<StockMovementListItem> Open, FinalizedMovementPage Finalized);

/// <summary>The answer of <c>GET /api/stock-movements/open-count</c>: the number of drafts for the start tile.</summary>
public sealed record OpenMovementCount(int Count);

/// <summary>
/// Reads the movement list (research R11): the drafts newest created first (at most 200), the finalized movements newest finalization
/// first in pages of 50, both with the same filters. Each page costs a fixed number of queries: the rows, the delivery and line
/// locations and the names of the page's ids, the totals and the reverts of the page's movements.
/// </summary>
public static class MovementPage
{
    /// <summary>The most drafts the open section shows (the spec assumes a handful).</summary>
    public const int OpenLimit = 200;

    public static async Task<StockMovementList> ReadAsync(KilianDbContext db, MovementCriteria criteria, CancellationToken cancellationToken)
    {
        var open = criteria.Status is "all" or "open"
            ? await ItemsAsync(
                db,
                await Filter(db, db.StockMovements.AsNoTracking().Where(m => m.Status == MovementStatus.Draft), criteria)
                    .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
                    .Take(OpenLimit)
                    .ToListAsync(cancellationToken),
                cancellationToken)
            : [];

        var finalized = criteria.Status is "all" or "finalized"
            ? Filter(db, db.StockMovements.AsNoTracking().Where(m => m.Status == MovementStatus.Finalized), criteria)
            : null;
        var matchCount = finalized is null ? 0 : await finalized.CountAsync(cancellationToken);
        var pageCount = FinalizedMovementPage.PageCountOf(matchCount);
        // A page beyond the last returns the last page (contract); an excluded section is always page 1.
        var page = finalized is null ? 1 : Math.Min(criteria.Page, pageCount);
        var items = finalized is null
            ? []
            : await ItemsAsync(db, await PageAsync(db, finalized, page, cancellationToken), cancellationToken);

        return new StockMovementList(open, new FinalizedMovementPage(items, page, FinalizedMovementPage.Size, pageCount, matchCount));
    }

    /// <summary>
    /// One page of the finalized movements in list order. The page is cut from the ids alone (so deep pages run on the covering index
    /// instead of sorting whole rows); then the page's entities are loaded by id and put back in that order.
    /// </summary>
    private static async Task<IReadOnlyList<StockMovement>> PageAsync(
        KilianDbContext db,
        IQueryable<StockMovement> finalized,
        int page,
        CancellationToken cancellationToken)
    {
        var pageIds = await finalized
            .OrderByDescending(m => m.EffectiveAt).ThenByDescending(m => m.Id)
            .Skip((page - 1) * FinalizedMovementPage.Size)
            .Take(FinalizedMovementPage.Size)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        if (pageIds.Count == 0)
        {
            return [];
        }

        var byId = await db.StockMovements.AsNoTracking().Where(m => pageIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, cancellationToken);
        return pageIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    /// <summary>
    /// The filters that apply to both sections: type, reason, and the origin and destination as <see cref="ItemsAsync"/> derives them
    /// for the Von and Nach columns (delivery: vendor and locations; transfer: source and destination; correction: the locations
    /// of lines that decrease and increase stock).
    /// </summary>
    private static IQueryable<StockMovement> Filter(KilianDbContext db, IQueryable<StockMovement> query, MovementCriteria criteria)
    {
        if (criteria.Type is { } type)
        {
            query = query.Where(m => m.Type == type);
        }

        if (criteria.ReasonId is { } reasonId)
        {
            query = query.Where(m => m.ReasonId == reasonId);
        }

        if (criteria.FromVendorId is { } vendorId)
        {
            query = query.Where(m => m.Type == MovementType.Delivery && m.VendorId == vendorId);
        }

        // Each location filter is an IN over a union of small, index-backed id sets (not an OR of correlated EXISTS over all movements).
        // Only corrections have lines with a location, and only deliveries have StockMovementLocations. A sale decreases stock at its register's location.
        if (criteria.FromLocationId is { } fromId)
        {
            var ids = db.StockMovements.Where(m => (m.Type == MovementType.Transfer || m.Type == MovementType.Sale) && m.SourceLocationId == fromId).Select(m => m.Id)
                .Concat(db.StockMovementLines.Where(l => l.LocationId == fromId && l.Quantity < 0).Select(l => l.MovementId));
            query = query.Where(m => ids.Contains(m.Id));
        }

        if (criteria.ToLocationId is { } toId)
        {
            var ids = db.StockMovementLocations.Where(l => l.LocationId == toId).Select(l => l.MovementId)
                .Concat(db.StockMovements.Where(m => m.Type == MovementType.Transfer && m.DestinationLocationId == toId).Select(m => m.Id))
                .Concat(db.StockMovementLines.Where(l => l.LocationId == toId && l.Quantity > 0).Select(l => l.MovementId));
            query = query.Where(m => ids.Contains(m.Id));
        }

        return query;
    }

    /// <summary>The rows of the given movements, in the order given.</summary>
    private static async Task<IReadOnlyList<StockMovementListItem>> ItemsAsync(
        KilianDbContext db,
        IReadOnlyList<StockMovement> movements,
        CancellationToken cancellationToken)
    {
        if (movements.Count == 0)
        {
            return [];
        }

        var ids = movements.Select(m => m.Id).ToList();

        var deliveryLocations = await db.StockMovementLocations.AsNoTracking()
            .Where(l => ids.Contains(l.MovementId))
            .Select(l => new { l.MovementId, l.LocationId, l.Position })
            .ToListAsync(cancellationToken);

        // Per movement and location of its lines: the largest and the smallest change (corrections: destinations and sources).
        var lineLocations = await db.StockMovementLines.AsNoTracking()
            .Where(l => ids.Contains(l.MovementId) && l.LocationId != null)
            .GroupBy(l => new { l.MovementId, l.LocationId })
            .Select(g => new { g.Key.MovementId, g.Key.LocationId, Increase = g.Max(l => l.Quantity), Decrease = g.Min(l => l.Quantity) })
            .ToListAsync(cancellationToken);

        var counts = (await (
                from c in db.StockMovementLineCounts.AsNoTracking()
                join l in db.StockMovementLines.AsNoTracking() on c.LineId equals l.Id
                where ids.Contains(l.MovementId)
                group c by l.MovementId into g
                select new { MovementId = g.Key, Total = g.Sum(c => c.Quantity) })
            .ToListAsync(cancellationToken))
            .ToDictionary(c => c.MovementId, c => c.Total);

        // Transfers and corrections: the plain sum (transfers) and the sum of the absolute changes (corrections).
        var lineTotals = (await db.StockMovementLines.AsNoTracking()
                .Where(l => ids.Contains(l.MovementId))
                .GroupBy(l => l.MovementId)
                .Select(g => new
                {
                    MovementId = g.Key,
                    Plain = g.Sum(l => l.Quantity),
                    Absolute = g.Sum(l => l.Quantity < 0 ? -l.Quantity : l.Quantity),
                })
                .ToListAsync(cancellationToken))
            .ToDictionary(t => t.MovementId, t => (Plain: t.Plain ?? 0m, Absolute: t.Absolute ?? 0m));

        var reverts = (await db.StockMovements.AsNoTracking()
                .Where(m => m.RevertsMovementId.HasValue && ids.Contains(m.RevertsMovementId.Value))
                .Select(m => new { Original = m.RevertsMovementId, m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt })
                .ToListAsync(cancellationToken))
            .ToDictionary(r => r.Original!.Value, r => MovementRef.Of(r.Id, r.Type, r.Status, r.CreatedAt, r.EffectiveAt, null));

        var locationIds = deliveryLocations.Select(l => l.LocationId)
            .Concat(lineLocations.Where(l => l.LocationId is not null).Select(l => l.LocationId!.Value))
            .Concat(movements.SelectMany(m => new[] { m.SourceLocationId, m.DestinationLocationId }).OfType<Guid>())
            .Distinct().ToList();
        var locations = await db.StockLocations.AsNoTracking().Where(l => locationIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => new LocationRef(l.Id, l.Name, l.IsActive), cancellationToken);

        var vendorIds = movements.Where(m => m.VendorId is not null).Select(m => m.VendorId!.Value).Distinct().ToList();
        var vendors = await db.Vendors.AsNoTracking().Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => VendorRef.From(v), cancellationToken);

        var reasonIds = movements.Where(m => m.ReasonId is not null).Select(m => m.ReasonId!.Value).Distinct().ToList();
        var reasons = await db.MovementReasons.AsNoTracking().Where(r => reasonIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => new ReasonRef(r.Id, r.Name, MovementReasonResponse.FixedKindName(r.FixedKind)), cancellationToken);

        var inventoryRuns = await InventoryRunRef.LoadAsync(db, movements.Select(m => m.InventoryRunId), cancellationToken);
        var registers = await RegisterTransactionLink.LoadAsync(db, ids, cancellationToken);

        var rows = new List<StockMovementListItem>(movements.Count);
        foreach (var movement in movements)
        {
            var id = movement.Id;
            var sources = new List<LocationRef>();
            var destinations = new List<LocationRef>();
            switch (movement.Type)
            {
                case MovementType.Delivery:
                    destinations = deliveryLocations.Where(l => l.MovementId == id).OrderBy(l => l.Position)
                        .Select(l => locations[l.LocationId]).ToList();
                    break;
                case MovementType.Sale:
                    if (movement.SourceLocationId is { } register)
                    {
                        sources.Add(locations[register]);
                    }

                    break;
                case MovementType.Transfer:
                    if (movement.SourceLocationId is { } source)
                    {
                        sources.Add(locations[source]);
                    }

                    if (movement.DestinationLocationId is { } destination)
                    {
                        destinations.Add(locations[destination]);
                    }

                    break;
                default:
                    var changes = lineLocations.Where(l => l.MovementId == id).ToList();
                    sources = changes.Where(c => c.Decrease < 0).Select(c => locations[c.LocationId!.Value])
                        .OrderBy(l => l.Name, StringComparer.Ordinal).ToList();
                    destinations = changes.Where(c => c.Increase > 0).Select(c => locations[c.LocationId!.Value])
                        .OrderBy(l => l.Name, StringComparer.Ordinal).ToList();
                    break;
            }

            var total = movement.Type switch
            {
                MovementType.Delivery => counts.GetValueOrDefault(id),
                MovementType.Transfer or MovementType.Sale => lineTotals.GetValueOrDefault(id).Plain,
                _ => lineTotals.GetValueOrDefault(id).Absolute,
            };
            var isDraft = movement.Status == MovementStatus.Draft;

            rows.Add(new StockMovementListItem(
                id,
                MovementResponse.TypeName(movement.Type),
                MovementResponse.StatusName(movement.Status),
                movement.CreatedAt,
                isDraft ? movement.CreatedAt : movement.EffectiveAt!.Value,
                movement.ReasonId is { } reasonId && reasons.TryGetValue(reasonId, out var reason) ? reason : null,
                movement.Type == MovementType.Delivery && movement.VendorId is { } vendorId && vendors.TryGetValue(vendorId, out var vendor) ? vendor : null,
                sources,
                destinations,
                MovementResponse.Plain(total),
                reverts.GetValueOrDefault(id),
                movement.EffectiveAt,
                movement.InventoryRunId is { } runId ? inventoryRuns.GetValueOrDefault(runId) : null,
                registers.GetValueOrDefault(id),
                ETags.Format(movement.RowVersion)));
        }

        return rows;
    }
}
