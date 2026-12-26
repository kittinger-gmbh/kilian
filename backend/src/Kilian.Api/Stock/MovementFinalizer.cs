using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// <c>POST /api/stock-movements/{id}/finalize</c> (research R6): books a draft into stock, all of it or nothing, in one transaction.
/// <list type="number">
/// <item>Read the movement with an update lock; not a draft is <c>notDraft</c>, a stale ETag 412.</item>
/// <item>Validate the document: <c>incomplete</c>, <c>noLines</c>, <c>zeroQuantity</c>, <c>articleDeleted</c> (in this order), then corrections: <c>directionNotAllowed</c>.</item>
/// <item>Lock the articles, then the locations, with update locks in index order (so two finalizations cannot deadlock and none can
/// read sums another is about to change); a deactivated article is <c>articleInactive</c>, a deactivated location is <c>locationInactive</c>.</item>
/// <item>Transfers and corrections: read the current sums of the affected (article, location) pairs in one grouped query (the locks
/// above keep them stable until commit); <c>stockChanged</c> (corrections), then <c>insufficientStock</c> (stock below 0).</item>
/// <item>Insert the ledger rows, set status and the finalized stamp, write the <c>Finalized</c> history entry, commit.</item>
/// </list>
/// What differs per type sits in a few small switches (<see cref="MissingHeaderFields"/>, <see cref="LineTotals"/>,
/// <see cref="AffectedLocationIds"/>, <see cref="LedgerFor"/>, <see cref="BookedPairs"/>); a deadlock (SQL error 1205) is retried
/// by the context's execution strategy, which runs the whole transaction again.
/// </summary>
public static class MovementFinalizer
{
    /// <summary>The result of <see cref="FinalizeAsync"/>: the refusal, or the type and line count of the booked movement.</summary>
    internal sealed record Outcome(DomainRefusal? Refusal, MovementType Type = MovementType.Delivery, int LineCount = 0);

    /// <summary>
    /// Books the draft <paramref name="id"/>. <paramref name="rowVersionIsCurrent"/> says whether the request's <c>If-Match</c> matches the
    /// locked movement's version (a mismatch is the 412 refusal).
    /// </summary>
    internal static async Task<Outcome> FinalizeAsync(
        Guid id,
        Func<byte[], bool> rowVersionIsCurrent,
        CurrentUser actor,
        DateTimeOffset now,
        KilianDbContext db,
        CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {
            var movement = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (movement is null)
            {
                return new Outcome(DomainRefusal.NotFound());
            }

            if (!rowVersionIsCurrent(movement.RowVersion))
            {
                return new Outcome(DomainRefusal.PreconditionFailed());
            }

            if (movement.Status != MovementStatus.Draft)
            {
                return new Outcome(DomainRefusal.Conflict("notDraft"));
            }

            await StockMovementQueries.LoadChildren(db, id, cancellationToken);
            if (Validate(movement) is { } invalid)
            {
                return new Outcome(invalid);
            }

            if (await CheckDirectionAsync(db, movement, cancellationToken) is { } directionRefusal)
            {
                return new Outcome(directionRefusal);
            }

            // Lock order: movement, articles, locations. A lock waits for a concurrent finalization of the same articles.
            var articleIds = movement.Lines.Select(l => l.ArticleId!.Value).Distinct().ToList();
            var lockedArticles = (await db.LockIdsAsync<Article>(articleIds, cancellationToken)).ToHashSet();
            if (lockedArticles.Count < articleIds.Count)
            {
                // Deleted after the lines were read: the article rows are gone, so are the references.
                var lineIds = movement.Lines.Where(l => !lockedArticles.Contains(l.ArticleId!.Value)).OrderBy(l => l.Position).Select(l => l.Id);
                return new Outcome(Refuse("articleDeleted", "lineIds", lineIds));
            }

            // Commission articles have no stock and take no delivery, transfer or correction (FR-016, research R7). Checked here too, for a line that
            // was stored before, so a finalize never books one.
            var commission = await CommissionCategory.ArticleIdsAsync(db, articleIds, cancellationToken);
            var commissionLines = movement.Lines.Where(l => commission.Contains(l.ArticleId!.Value)).OrderBy(l => l.Position).Select(l => l.Id).ToList();
            if (commissionLines.Count > 0)
            {
                return new Outcome(Refuse("commissionArticle", "lineIds", commissionLines));
            }

            // The articles are locked: an article moved to another vendor since it was added is found here (change plan C11).
            if (movement.Type == MovementType.Delivery)
            {
                var foreign = (await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id) && a.VendorId != movement.VendorId)
                    .Select(a => a.Id).ToListAsync(cancellationToken)).ToHashSet();
                var mismatched = movement.Lines.Where(l => foreign.Contains(l.ArticleId!.Value)).OrderBy(l => l.Position).Select(l => l.Id).ToList();
                if (mismatched.Count > 0)
                {
                    return new Outcome(Refuse("vendorMismatch", "lineIds", mismatched));
                }
            }

            // A deactivated article gets no new movement (change plan C13), also when it was deactivated after it was added.
            var deactivated = (await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id) && !a.IsActive)
                .Select(a => a.Id).ToListAsync(cancellationToken)).ToHashSet();
            var inactiveLines = movement.Lines.Where(l => deactivated.Contains(l.ArticleId!.Value)).OrderBy(l => l.Position).Select(l => l.Id).ToList();
            if (inactiveLines.Count > 0)
            {
                return new Outcome(Refuse("articleInactive", "lineIds", inactiveLines));
            }

            var locationIds = AffectedLocationIds(movement);
            await db.LockIdsAsync<StockLocation>(locationIds, cancellationToken);
            var inactive = await db.StockLocations.AsNoTracking()
                .Where(l => locationIds.Contains(l.Id) && !l.IsActive)
                .Select(l => l.Id).ToListAsync(cancellationToken);
            if (inactive.Count > 0)
            {
                return new Outcome(Refuse("locationInactive", "locationIds", inactive.Order()));
            }

            if (await CheckStockAsync(db, movement, cancellationToken) is { } stockRefusal)
            {
                return new Outcome(stockRefusal);
            }

            var ledger = LedgerFor(movement);
            foreach (var row in ledger)
            {
                row.EffectiveAt = now;
            }

            db.StockEntries.AddRange(ledger);
            var changes = MovementLedger.FinalizedChanges(movement);
            movement.Status = MovementStatus.Finalized;
            movement.FinalizedAt = now;
            movement.EffectiveAt = now;
            movement.FinalizedByName = actor.DisplayName;
            movement.LastChangedAt = now;
            movement.LastChangedById = actor.Id;
            movement.LastChangedByName = actor.DisplayName;
            HistoryWriter.Add(db, HistoryEntityType.StockMovement, id, HistoryEvent.Finalized, actor, now, changes);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, movement.Type, movement.Lines.Count);
        }, cancellationToken);
    }

    /// <summary>
    /// The first refusal of the movement as it is stored, in the order <c>incomplete</c>, <c>noLines</c>, <c>zeroQuantity</c>,
    /// <c>articleDeleted</c>; <c>null</c> when it can be booked. Needs lines, counts and locations loaded.
    /// </summary>
    internal static DomainRefusal? Validate(StockMovement movement)
    {
        var missing = MissingHeaderFields(movement);
        if (missing.Count > 0)
        {
            return Refuse("incomplete", "fields", missing);
        }

        if (movement.Lines.Count == 0)
        {
            return DomainRefusal.Conflict("noLines");
        }

        var lines = movement.Lines.OrderBy(l => l.Position).ToList();
        var totals = LineTotals(movement);
        // A delivery or transfer line books a positive quantity; a correction line any change but 0.
        var zero = lines.Where(l => movement.Type == MovementType.Correction ? totals[l.Id] == 0m : totals[l.Id] <= 0m).Select(l => l.Id).ToList();
        if (zero.Count > 0)
        {
            return Refuse("zeroQuantity", "lineIds", zero);
        }

        var deleted = lines.Where(l => l.ArticleId is null).Select(l => l.Id).ToList();
        return deleted.Count > 0 ? Refuse("articleDeleted", "lineIds", deleted) : null;
    }

    /// <summary>
    /// A correction's lines must change the stock in the direction the reason allows. Checked on finalize against the reason as it is
    /// now (the setting may have changed since the draft was saved). Reverts (reason Storno) and other types are not checked.
    /// <c>directionNotAllowed</c> lists the line ids; <c>null</c> when fine.
    /// </summary>
    private static async Task<DomainRefusal?> CheckDirectionAsync(KilianDbContext db, StockMovement movement, CancellationToken cancellationToken)
    {
        if (movement.Type != MovementType.Correction || movement.RevertsMovementId is not null || movement.ReasonId is not { } reasonId)
        {
            return null;
        }

        var reason = await db.MovementReasons.AsNoTracking().Where(r => r.Id == reasonId)
            .Select(r => new { r.CorrectionDirection }).FirstOrDefaultAsync(cancellationToken);
        if (reason is null || reason.CorrectionDirection == CorrectionDirection.Both)
        {
            return null;
        }

        var lineIds = movement.Lines.OrderBy(l => l.Position)
            .Where(l => !CorrectionDirections.Allows(reason.CorrectionDirection, l.Quantity ?? 0m))
            .Select(l => l.Id).ToList();
        return lineIds.Count == 0
            ? null
            : DomainRefusal.Conflict("directionNotAllowed", new Dictionary<string, object?>
            {
                ["lineIds"] = lineIds,
                ["direction"] = CorrectionDirections.Name(reason.CorrectionDirection),
            });
    }

    /// <summary>The header fields that are still empty, in the order the editor shows them (<c>incomplete.fields</c>).</summary>
    private static List<string> MissingHeaderFields(StockMovement movement)
    {
        switch (movement.Type)
        {
            case MovementType.Delivery:
                var missing = new List<string>();
                if (movement.VendorId is null)
                {
                    missing.Add("vendor");
                }

                if (movement.Locations.Count == 0)
                {
                    missing.Add("locations");
                }

                return missing;
            case MovementType.Transfer:
                var transferMissing = new List<string>();
                if (movement.SourceLocationId is null)
                {
                    transferMissing.Add("source");
                }

                if (movement.DestinationLocationId is null)
                {
                    transferMissing.Add("destination");
                }

                return transferMissing;
            case MovementType.Correction:
                var correctionMissing = new List<string>();
                if (movement.ReasonId is null)
                {
                    correctionMissing.Add("reason");
                }

                if (movement.Lines.Any(l => l.LocationId is null))
                {
                    correctionMissing.Add("lineLocations");
                }

                return correctionMissing;
            default:
                throw new NotSupportedException($"Movements of type {movement.Type} cannot be finalized.");
        }
    }

    /// <summary>The quantity each line books (by line id): a count total, a transfer quantity or a signed correction change; 0 is <c>zeroQuantity</c>.</summary>
    private static Dictionary<Guid, decimal> LineTotals(StockMovement movement) =>
        movement.Type switch
        {
            MovementType.Delivery => movement.Lines.ToDictionary(l => l.Id, l => l.Counts.Sum(c => c.Quantity)),
            _ => movement.Lines.ToDictionary(l => l.Id, l => l.Quantity ?? 0m),
        };

    /// <summary>The locations the movement books at, to lock and to check for <c>locationInactive</c>.</summary>
    private static List<Guid> AffectedLocationIds(StockMovement movement) =>
        movement.Type switch
        {
            MovementType.Delivery => movement.Locations.Select(l => l.LocationId).Distinct().ToList(),
            MovementType.Transfer => new[] { movement.SourceLocationId!.Value, movement.DestinationLocationId!.Value }.Distinct().ToList(),
            _ => movement.Lines.Select(l => l.LocationId!.Value).Distinct().ToList(),
        };

    private static IReadOnlyList<StockEntry> LedgerFor(StockMovement movement) =>
        movement.Type switch
        {
            MovementType.Delivery => MovementLedger.ForDelivery(movement),
            MovementType.Transfer => MovementLedger.ForTransfer(movement),
            _ => MovementLedger.ForCorrection(movement),
        };

    /// <summary>
    /// What a transfer or correction line does to one (article, location) pair: a transfer line takes its quantity from the source and
    /// adds it at the destination, a correction line adds its signed change at its location. Deliveries only add and are not checked.
    /// </summary>
    private static IEnumerable<(StockMovementLine Line, Guid ArticleId, Guid LocationId, decimal Delta)> BookedPairs(StockMovement movement)
    {
        foreach (var line in movement.Lines.OrderBy(l => l.Position))
        {
            var quantity = line.Quantity ?? 0m;
            switch (movement.Type)
            {
                case MovementType.Transfer:
                    yield return (line, line.ArticleId!.Value, movement.SourceLocationId!.Value, -quantity);
                    yield return (line, line.ArticleId!.Value, movement.DestinationLocationId!.Value, quantity);
                    break;
                case MovementType.Correction:
                    yield return (line, line.ArticleId!.Value, line.LocationId!.Value, quantity);
                    break;
            }
        }
    }

    /// <summary>
    /// Research R6 steps 4 to 6 for transfers and corrections, after the locks: the current sums of the affected pairs in one grouped
    /// query; <c>stockChanged</c> for correction lines entered as a new count whose base stock is no longer the stock (nothing is
    /// written, the client recalculates), then <c>insufficientStock</c> for every pair that would end below 0. <c>null</c> when fine.
    /// </summary>
    private static async Task<DomainRefusal?> CheckStockAsync(KilianDbContext db, StockMovement movement, CancellationToken cancellationToken)
    {
        if (movement.Type == MovementType.Delivery)
        {
            return null;
        }

        var booked = BookedPairs(movement).ToList();
        var articleIds = booked.Select(b => b.ArticleId).Distinct().ToList();
        var locationIds = booked.Select(b => b.LocationId).Distinct().ToList();
        var sums = (await db.StockEntries.AsNoTracking()
                .Where(e => articleIds.Contains(e.ArticleId) && locationIds.Contains(e.LocationId))
                .GroupBy(e => new { e.ArticleId, e.LocationId })
                .Select(g => new { g.Key.ArticleId, g.Key.LocationId, Total = g.Sum(e => e.Delta) })
                .ToListAsync(cancellationToken))
            .ToDictionary(s => (s.ArticleId, s.LocationId), s => s.Total);
        decimal Current(Guid articleId, Guid locationId) => sums.GetValueOrDefault((articleId, locationId));

        var changed = booked
            .Where(b => b.Line.EnteredAs == EnteredAs.NewCount && b.Line.BaseStock != Current(b.ArticleId, b.LocationId))
            .Select(b => new Dictionary<string, object?>
            {
                ["lineId"] = b.Line.Id,
                ["articleId"] = b.ArticleId,
                ["locationId"] = b.LocationId,
                ["baseStock"] = b.Line.BaseStock is { } baseStock ? MovementResponse.Plain(baseStock) : null,
                ["currentStock"] = MovementResponse.Plain(Current(b.ArticleId, b.LocationId)),
            })
            .ToList();
        if (changed.Count > 0)
        {
            return Refuse("stockChanged", "lines", changed);
        }

        var resulting = booked
            .GroupBy(b => (b.ArticleId, b.LocationId))
            .ToDictionary(g => g.Key, g => Current(g.Key.ArticleId, g.Key.LocationId) + g.Sum(b => b.Delta));
        var tooLow = booked
            .Where(b => b.Delta < 0 && resulting[(b.ArticleId, b.LocationId)] < 0)
            .Select(b => new Dictionary<string, object?>
            {
                ["lineId"] = b.Line.Id,
                ["articleId"] = b.ArticleId,
                ["locationId"] = b.LocationId,
                ["available"] = MovementResponse.Plain(Current(b.ArticleId, b.LocationId)),
            })
            .ToList();
        return tooLow.Count > 0 ? Refuse("insufficientStock", "lines", tooLow) : null;
    }

    private static DomainRefusal Refuse<T>(string code, string member, IEnumerable<T> values) =>
        DomainRefusal.Conflict(code, new Dictionary<string, object?> { [member] = values.ToList() });
}
