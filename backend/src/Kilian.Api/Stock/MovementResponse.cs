using System.Text.Json.Serialization;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Inventory;
using Kilian.Api.MovementReasons;
using Kilian.Api.Pos;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>The <c>LocationRef</c> schema: a stock location as shown inside a movement.</summary>
public sealed record LocationRef(Guid Id, string Name, bool IsActive);

/// <summary>The <c>ReasonRef</c> schema: a movement reason as shown inside a movement.</summary>
public sealed record ReasonRef(Guid Id, string Name, string? FixedKind);

/// <summary>
/// The <c>MovementRef</c> schema: another movement (the one this reverts, or the revert of this one). <see cref="EffectiveAt"/> is
/// <c>null</c> for drafts; <see cref="InventoryRun"/> is set on the correction an inventory booking created.
/// </summary>
public sealed record MovementRef(Guid Id, string Type, string Status, DateTimeOffset CreatedAt, DateTimeOffset? EffectiveAt, InventoryRunRef? InventoryRun)
{
    public static MovementRef Of(Guid id, MovementType type, MovementStatus status, DateTimeOffset createdAt, DateTimeOffset? effectiveAt, InventoryRunRef? run) =>
        new(id, MovementResponse.TypeName(type), MovementResponse.StatusName(status), createdAt, effectiveAt, run);
}

/// <summary>The <c>LineArticle</c> schema: the article of a line with its current state, including its current main EAN (or none).</summary>
public sealed record LineArticle(Guid Id, string Name, bool IsActive, string? MainEan);

/// <summary>The <c>MovementStamp</c> schema: when and by whom (both roles see the person, spec assumption).</summary>
public sealed record MovementStamp(DateTimeOffset At, string By);

/// <summary>
/// The <c>RegisterTransactionLink</c> schema (feature 010): the sale or cancellation a sale movement was written with. <c>null</c> for
/// every other movement.
/// </summary>
public sealed record RegisterTransactionLink(Guid RegisterId, string RegisterName, Guid TransactionId, int Number, string Kind)
{
    /// <summary>The links of the given movements (one query for the transactions, one for their registers); movements without one are absent.</summary>
    public static async Task<IReadOnlyDictionary<Guid, RegisterTransactionLink>> LoadAsync(
        KilianDbContext db,
        IEnumerable<Guid> movementIds,
        CancellationToken cancellationToken)
    {
        var ids = movementIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, RegisterTransactionLink>();
        }

        var rows = await db.RegisterTransactions.AsNoTracking()
            .Where(t => t.StockMovementId != null && ids.Contains(t.StockMovementId.Value))
            .Join(
                db.Registers.AsNoTracking(),
                t => t.RegisterId,
                r => r.Id,
                (t, r) => new { MovementId = t.StockMovementId!.Value, t.Id, t.RegisterId, r.Name, t.Number, t.Kind })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            r => r.MovementId,
            r => new RegisterTransactionLink(r.RegisterId, r.Name, r.Id, r.Number, r.Kind == TransactionKind.Cancellation ? "cancellation" : "sale"));
    }
}

/// <summary>A count of a delivery line at one location (<c>StockMovementLine.counts</c>).</summary>
public sealed record LineCountResponse(Guid LocationId, decimal Quantity);

/// <summary>
/// The <c>StockMovementLine</c> schema. <see cref="HasStock"/> is <c>false</c> for a line of a commission article (feature 017, FR-015),
/// which changes no stock ("ohne Bestand"); only sale movements have such lines.
/// </summary>
public sealed record MovementLineResponse(
    Guid Id,
    LineArticle? Article,
    string ArticleName,
    bool HasStock,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LocationRef? Location,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LineCountResponse>? Counts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EnteredAs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? BaseStock,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Available);

/// <summary>The <c>StockMovement</c> schema.</summary>
public sealed record MovementResponse(
    Guid Id,
    string Type,
    string Status,
    ReasonRef? Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VendorRef? Vendor,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LocationRef>? Locations,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LocationRef? SourceLocation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LocationRef? DestinationLocation,
    IReadOnlyList<MovementLineResponse> Lines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MovementRef? Reverts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MovementRef? RevertedBy,
    InventoryRunRef? InventoryRun,
    RegisterTransactionLink? RegisterTransaction,
    MovementStamp Created,
    MovementStamp LastChanged,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MovementStamp? Finalized,
    DateTimeOffset? EffectiveAt,
    string Etag)
{
    public static string TypeName(MovementType type) => type switch
    {
        MovementType.Delivery => "delivery",
        MovementType.Transfer => "transfer",
        MovementType.Sale => "sale",
        _ => "correction",
    };

    public static string StatusName(MovementStatus status) => status == MovementStatus.Draft ? "draft" : "finalized";

    /// <summary>
    /// The current stock a draft line is entered against (<c>available</c>): at the transfer source, or at the correction line's location.
    /// Summed from the ledger, keyed by line id; empty for finalized movements and for deliveries.
    /// </summary>
    private static async Task<Dictionary<Guid, decimal>> AvailableAsync(KilianDbContext db, StockMovement movement, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, decimal>();
        if (movement.Status != MovementStatus.Draft)
        {
            return result;
        }

        var wanted = new List<(Guid LineId, Guid ArticleId, Guid LocationId)>();
        foreach (var line in movement.Lines)
        {
            var location = movement.Type switch
            {
                MovementType.Transfer => movement.SourceLocationId,
                MovementType.Correction => line.LocationId,
                _ => null,
            };
            if (line.ArticleId is { } articleId && location is { } locationId)
            {
                wanted.Add((line.Id, articleId, locationId));
            }
        }

        if (wanted.Count == 0)
        {
            return result;
        }

        var articleIds = wanted.Select(w => w.ArticleId).Distinct().ToList();
        var locationIds = wanted.Select(w => w.LocationId).Distinct().ToList();
        var sums = await db.StockEntries.AsNoTracking()
            .Where(e => articleIds.Contains(e.ArticleId) && locationIds.Contains(e.LocationId))
            .GroupBy(e => new { e.ArticleId, e.LocationId })
            .Select(g => new { g.Key.ArticleId, g.Key.LocationId, Total = g.Sum(e => e.Delta) })
            .ToListAsync(cancellationToken);
        var byPair = sums.ToDictionary(s => (s.ArticleId, s.LocationId), s => s.Total);
        foreach (var (lineId, articleId, locationId) in wanted)
        {
            result[lineId] = byPair.GetValueOrDefault((articleId, locationId));
        }

        return result;
    }

    /// <summary>The number without trailing zeros (the database returns 2.500 for 2.5).</summary>
    public static decimal Plain(decimal value) => value / 1.0000000000000000000000000000m;

    /// <summary>
    /// Reads one movement with its lines and everything shown with them. Returns <c>null</c> when it does not exist. The reads are not
    /// locked: an answer to a write is read after the commit.
    /// </summary>
    public static async Task<MovementResponse?> ReadAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var movement = await db.StockMovements.AsNoTracking()
            .Include(m => m.Locations)
            .Include(m => m.Lines).ThenInclude(l => l.Counts)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (movement is null)
        {
            return null;
        }

        var locationIds = movement.Locations.Select(l => l.LocationId)
            .Concat(movement.Lines.Where(l => l.LocationId is not null).Select(l => l.LocationId!.Value))
            .Concat(movement.Lines.SelectMany(l => l.Counts.Select(c => c.LocationId)))
            .Concat(new[] { movement.SourceLocationId, movement.DestinationLocationId }.OfType<Guid>())
            .Distinct().ToList();
        var locations = await db.StockLocations.AsNoTracking().Where(l => locationIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => new LocationRef(l.Id, l.Name, l.IsActive), cancellationToken);

        var articleIds = movement.Lines.Where(l => l.ArticleId is not null).Select(l => l.ArticleId!.Value).Distinct().ToList();
        var articles = await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id))
            .Select(a => new LineArticle(
                a.Id,
                a.Name,
                a.IsActive,
                a.Eans.Where(e => e.IsMain).Select(e => e.Ean).FirstOrDefault()))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var commission = await CommissionCategory.ArticleIdsAsync(db, articleIds, cancellationToken);

        ReasonRef? reason = null;
        if (movement.ReasonId is { } reasonId)
        {
            var row = await db.MovementReasons.AsNoTracking().FirstAsync(r => r.Id == reasonId, cancellationToken);
            reason = new ReasonRef(row.Id, row.Name, MovementReasonResponse.FixedKindName(row.FixedKind));
        }

        VendorRef? vendor = null;
        if (movement.VendorId is { } vendorId)
        {
            vendor = VendorRef.From(await db.Vendors.AsNoTracking().FirstAsync(v => v.Id == vendorId, cancellationToken));
        }

        MovementRef? reverts = null;
        if (movement.RevertsMovementId is { } revertsId)
        {
            if (await db.StockMovements.AsNoTracking().Where(m => m.Id == revertsId)
                .Select(m => new { m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt, m.InventoryRunId }).FirstOrDefaultAsync(cancellationToken) is { } original)
            {
                var originalRun = (await InventoryRunRef.LoadAsync(db, [original.InventoryRunId], cancellationToken)).GetValueOrDefault(original.InventoryRunId ?? Guid.Empty);
                reverts = MovementRef.Of(original.Id, original.Type, original.Status, original.CreatedAt, original.EffectiveAt, originalRun);
            }
        }

        var revert = await db.StockMovements.AsNoTracking().Where(m => m.RevertsMovementId == id)
            .Select(m => new { m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt }).FirstOrDefaultAsync(cancellationToken);

        // The run an inventory booking came from (feature 007): the details title it by its effective time and link the run.
        var inventoryRun = movement.InventoryRunId is { } runId
            ? (await InventoryRunRef.LoadAsync(db, [runId], cancellationToken)).GetValueOrDefault(runId)
            : null;

        var register = (await RegisterTransactionLink.LoadAsync(db, [id], cancellationToken)).GetValueOrDefault(id);

        var available = await AvailableAsync(db, movement, cancellationToken);
        var isDelivery = movement.Type == MovementType.Delivery;
        var lines = movement.Lines.OrderBy(l => l.Position).Select(line => new MovementLineResponse(
            line.Id,
            line.ArticleId is { } articleId && articles.TryGetValue(articleId, out var article) ? article : null,
            line.ArticleName,
            !(line.ArticleId is { } lineArticleId && commission.Contains(lineArticleId)),
            line.LocationId is { } locationId ? locations[locationId] : null,
            line.Quantity is { } quantity ? Plain(quantity) : null,
            isDelivery
                ? line.Counts.OrderBy(c => movement.Locations.First(l => l.LocationId == c.LocationId).Position)
                    .Select(c => new LineCountResponse(c.LocationId, Plain(c.Quantity))).ToList()
                : null,
            line.EnteredAs is { } entered ? (entered == EnteredAs.Change ? "change" : "newCount") : null,
            line.BaseStock is { } baseStock ? Plain(baseStock) : null,
            available.TryGetValue(line.Id, out var stock) ? Plain(stock) : null)).ToList();

        return new MovementResponse(
            movement.Id,
            TypeName(movement.Type),
            StatusName(movement.Status),
            reason,
            vendor,
            isDelivery ? movement.Locations.OrderBy(l => l.Position).Select(l => locations[l.LocationId]).ToList() : null,
            movement.SourceLocationId is { } source ? locations[source] : null,
            movement.DestinationLocationId is { } destination ? locations[destination] : null,
            lines,
            reverts,
            revert is null ? null : MovementRef.Of(revert.Id, revert.Type, revert.Status, revert.CreatedAt, revert.EffectiveAt, null),
            inventoryRun,
            register,
            new MovementStamp(movement.CreatedAt, movement.CreatedByName),
            new MovementStamp(movement.LastChangedAt, movement.LastChangedByName),
            movement.FinalizedAt is { } finalizedAt ? new MovementStamp(finalizedAt, movement.FinalizedByName ?? string.Empty) : null,
            movement.EffectiveAt,
            ETags.Format(movement.RowVersion));
    }
}

/// <summary>The <c>StockMovementDocument</c> schema, for the OpenAPI document only: the body is read by <see cref="MovementDocument"/>.</summary>
public sealed record StockMovementDocument(
    Guid? ReasonId,
    Guid? VendorId,
    IReadOnlyList<Guid>? LocationIds,
    Guid? SourceLocationId,
    Guid? DestinationLocationId,
    IReadOnlyList<DocumentLineSchema> Lines);

/// <summary>The <c>StockMovementCreate</c> schema, for the OpenAPI document only: a document plus the movement's type.</summary>
public sealed record StockMovementCreate(
    string Type,
    Guid? ReasonId,
    Guid? VendorId,
    IReadOnlyList<Guid>? LocationIds,
    Guid? SourceLocationId,
    Guid? DestinationLocationId,
    IReadOnlyList<DocumentLineSchema> Lines);

/// <summary>A line of the document schemas (the contract defines it inline).</summary>
public sealed record DocumentLineSchema(
    Guid Id,
    Guid ArticleId,
    Guid? LocationId,
    decimal? Quantity,
    IReadOnlyList<DocumentCountSchema>? Counts,
    string? EnteredAs,
    decimal? BaseStock);

/// <summary>A count of the document schemas (the contract defines it inline).</summary>
public sealed record DocumentCountSchema(Guid LocationId, decimal Quantity);
