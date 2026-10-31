using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// <c>POST /api/stock-movements/{id}/finalize</c> (research R6): books a draft into stock, all of it or nothing, in one transaction.
/// <list type="number">
/// <item>Read the movement with an update lock; not a draft is <c>notDraft</c>, a stale ETag 412.</item>
/// <item>Validate the document: <c>incomplete</c>, <c>noLines</c>, <c>zeroQuantity</c>, <c>articleDeleted</c> (in this order).</item>
/// <item>Lock the articles, then the locations, with update locks in index order (so two finalizations cannot deadlock and none can
/// read sums another is about to change); a deactivated location is <c>locationInactive</c>.</item>
/// <item>Insert the ledger rows, set status and the finalized stamp, write the <c>Finalized</c> history entry, commit.</item>
/// </list>
/// What differs per type sits in four small switches (<see cref="MissingHeaderFields"/>, <see cref="LineTotals"/>,
/// <see cref="AffectedLocationIds"/>, <see cref="LedgerFor"/>); transfers and corrections add their arms and, between locking and
/// inserting, the stock checks (<c>stockChanged</c>, <c>insufficientStock</c>) without touching the delivery path.
/// </summary>
public static class MovementFinalizer
{
    private const string LogCategory = "Kilian.Api.Stock";

    private sealed record Outcome(IResult? Refusal);

    public static async Task<IResult> Finalize(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await StockMovementEndpoints.CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var movement = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (movement is null)
            {
                return new Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(context.Request, movement.RowVersion) is { } stale)
            {
                return new Outcome(stale);
            }

            if (movement.Status != MovementStatus.Draft)
            {
                return new Outcome(StockMovementEndpoints.NotDraft());
            }

            await StockMovementEndpoints.LoadChildren(db, id, cancellationToken);
            if (Validate(movement) is { } invalid)
            {
                return new Outcome(invalid);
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

            var locationIds = AffectedLocationIds(movement);
            await db.LockIdsAsync<StockLocation>(locationIds, cancellationToken);
            var inactive = await db.StockLocations.AsNoTracking()
                .Where(l => locationIds.Contains(l.Id) && !l.IsActive)
                .Select(l => l.Id).ToListAsync(cancellationToken);
            if (inactive.Count > 0)
            {
                return new Outcome(Refuse("locationInactive", "locationIds", inactive.Order()));
            }

            db.StockEntries.AddRange(LedgerFor(movement));
            var changes = MovementLedger.FinalizedChanges(movement);
            movement.Status = MovementStatus.Finalized;
            movement.FinalizedAt = now;
            movement.FinalizedByName = actor.DisplayName;
            movement.LastChangedAt = now;
            movement.LastChangedById = actor.Id;
            movement.LastChangedByName = actor.DisplayName;
            db.HistoryEntries.Add(StockMovementEndpoints.NewEntry(actor, now, id, HistoryEvent.Finalized, changes));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null);
        });

        if (outcome.Refusal is { } refused)
        {
            logger.LogInformation("Stock movement {Id} {Event} refused", id, HistoryEvent.Finalized);
            return await StockMovementEndpoints.WithCurrentMovement(context, db, id, refused, cancellationToken) ?? refused;
        }

        logger.LogInformation("Stock movement {Id} {Event}", id, HistoryEvent.Finalized);
        return await StockMovementEndpoints.Ok(context, db, id, cancellationToken);
    }

    /// <summary>
    /// The first refusal of the movement as it is stored, in the order <c>incomplete</c>, <c>noLines</c>, <c>zeroQuantity</c>,
    /// <c>articleDeleted</c>; <c>null</c> when it can be booked. Needs lines, counts and locations loaded.
    /// </summary>
    internal static IResult? Validate(StockMovement movement)
    {
        var missing = MissingHeaderFields(movement);
        if (missing.Count > 0)
        {
            return Refuse("incomplete", "fields", missing);
        }

        if (movement.Lines.Count == 0)
        {
            return StockMovementEndpoints.Refusal("noLines");
        }

        var lines = movement.Lines.OrderBy(l => l.Position).ToList();
        var totals = LineTotals(movement);
        var zero = lines.Where(l => totals[l.Id] <= 0).Select(l => l.Id).ToList();
        if (zero.Count > 0)
        {
            return Refuse("zeroQuantity", "lineIds", zero);
        }

        var deleted = lines.Where(l => l.ArticleId is null).Select(l => l.Id).ToList();
        return deleted.Count > 0 ? Refuse("articleDeleted", "lineIds", deleted) : null;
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
            default:
                throw new NotSupportedException($"Movements of type {movement.Type} cannot be finalized yet.");
        }
    }

    /// <summary>The quantity each line books (by line id); a line must book more than 0 (<c>zeroQuantity</c>).</summary>
    private static Dictionary<Guid, decimal> LineTotals(StockMovement movement) =>
        movement.Type switch
        {
            MovementType.Delivery => movement.Lines.ToDictionary(l => l.Id, l => l.Counts.Sum(c => c.Quantity)),
            _ => throw new NotSupportedException($"Movements of type {movement.Type} cannot be finalized yet."),
        };

    /// <summary>The locations the movement books at, to lock and to check for <c>locationInactive</c>.</summary>
    private static List<Guid> AffectedLocationIds(StockMovement movement) =>
        movement.Type switch
        {
            MovementType.Delivery => movement.Locations.Select(l => l.LocationId).Distinct().ToList(),
            _ => throw new NotSupportedException($"Movements of type {movement.Type} cannot be finalized yet."),
        };

    private static IReadOnlyList<StockEntry> LedgerFor(StockMovement movement) =>
        movement.Type switch
        {
            MovementType.Delivery => MovementLedger.ForDelivery(movement),
            _ => throw new NotSupportedException($"Movements of type {movement.Type} cannot be finalized yet."),
        };

    private static IResult Refuse<T>(string code, string member, IEnumerable<T> values) =>
        StockMovementEndpoints.Refusal(code, new Dictionary<string, object?> { [member] = values.ToList() });
}
