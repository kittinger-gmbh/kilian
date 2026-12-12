using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>
/// The transactions of the inventory run writes: create, change, delete, close and reopen. Every one runs in one transaction that first
/// locks the run, then the location it moves to (lock order as before the split). Refusals are data (<see cref="DomainRefusal"/>); the
/// endpoint answers them.
/// </summary>
internal static class InventoryRunService
{
    /// <summary>
    /// What a transaction produced: a refusal (with its code for the log), the 409 field conflicts of the location, or the run it wrote.
    /// </summary>
    internal sealed record Outcome(DomainRefusal? Refusal, string? Code = null, Guid? RunId = null, bool Changed = true, Dictionary<string, string[]>? Conflicts = null)
    {
        /// <summary>The problem answer of the refusal or of the field conflicts; <c>null</c> when the transaction wrote the run.</summary>
        public IResult? Answer => Conflicts is not null
            ? Results.ValidationProblem(Conflicts, statusCode: StatusCodes.Status409Conflict)
            : Refusal?.ToResult();
    }

    /// <summary>409 <c>runExists</c> with the unbooked run of the location (other than <paramref name="exceptRunId"/>); <c>null</c> when none.</summary>
    internal static async Task<DomainRefusal?> RunExistsRefusal(KilianDbContext db, Guid locationId, Guid? exceptRunId, CancellationToken cancellationToken)
    {
        var query = db.InventoryRuns.AsNoTracking().Where(r => r.LocationId == locationId && r.Status != InventoryStatus.Booked);
        if (exceptRunId is { } except)
        {
            query = query.Where(r => r.Id != except);
        }

        var runId = await query.Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (runId is null)
        {
            return null;
        }

        var runs = await InventoryRunRef.LoadAsync(db, [runId], cancellationToken);
        return DomainRefusal.Conflict("runExists", new Dictionary<string, object?> { ["run"] = runs.GetValueOrDefault(runId.Value) });
    }

    /// <summary>409 <c>dateNotAfterBooked</c> when a booked run of the location has the same or a later Stichtag; <c>null</c> when fine.</summary>
    internal static async Task<DomainRefusal?> DateNotAfterBookedRefusal(KilianDbContext db, Guid locationId, DateOnly inventoryDate, CancellationToken cancellationToken)
    {
        var lastBooked = await db.InventoryRuns.AsNoTracking()
            .Where(r => r.LocationId == locationId && r.Status == InventoryStatus.Booked)
            .OrderByDescending(r => r.InventoryDate)
            .Select(r => (DateOnly?)r.InventoryDate)
            .FirstOrDefaultAsync(cancellationToken);
        return lastBooked is { } date && inventoryDate <= date
            ? DomainRefusal.Conflict("dateNotAfterBooked", new Dictionary<string, object?> { ["lastBookedDate"] = date })
            : null;
    }

    internal static Outcome Refuse(string code, IReadOnlyDictionary<string, object?>? members = null) => new(DomainRefusal.Conflict(code, members), code);

    /// <summary>A 409 validation problem for the location field (<c>notFound</c> or <c>inactive</c>).</summary>
    internal static Outcome LocationConflict(string code) =>
        new(null, code, Conflicts: new Dictionary<string, string[]> { ["locationId"] = [code] });

    /// <summary>The close transaction: the run lock, the ETag under it, then Open to Closed from the day after the Stichtag on.</summary>
    internal static async Task<Outcome> CloseAsync(KilianDbContext db, Guid id, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, DateTimeOffset now, ShopClock shop, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(DomainRefusal.NotFound());
            }

            if (!rowVersionIsCurrent(run.RowVersion))
            {
                return new Outcome(DomainRefusal.PreconditionFailed());
            }

            if (run.Status != InventoryStatus.Open)
            {
                return Refuse("notOpen");
            }

            // The count is closable from the day after the Stichtag, when its Stichzeitpunkt has passed (research R2).
            if (!shop.HasPassed(run.InventoryDate, now))
            {
                return Refuse("tooEarly", new Dictionary<string, object?> { ["closableFrom"] = shop.ClosableFrom(run.InventoryDate) });
            }

            run.Status = InventoryStatus.Closed;
            run.LastChangedAt = now;
            run.LastChangedById = actor.Id;
            run.LastChangedByName = actor.DisplayName;
            HistoryWriter.Add(db, HistoryEntityType.InventoryRun, id, HistoryEvent.Closed, actor, now, []);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: id);
        }, cancellationToken);
    }

    /// <summary>The reopen transaction: the run lock, the ETag under it, then Closed to Open with the revaluation of the entries.</summary>
    internal static async Task<Outcome> ReopenAsync(KilianDbContext db, Guid id, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(DomainRefusal.NotFound());
            }

            if (!rowVersionIsCurrent(run.RowVersion))
            {
                return new Outcome(DomainRefusal.PreconditionFailed());
            }

            if (run.Status == InventoryStatus.Booked)
            {
                return Refuse("booked");
            }

            if (run.Status != InventoryStatus.Closed)
            {
                return Refuse("notClosed");
            }

            // The entries that are not individually adjusted take their article's current default (research R6).
            var revalued = await Valuation.RevalueRunAsync(db, id, cancellationToken);
            run.Status = InventoryStatus.Open;
            run.LastChangedAt = now;
            run.LastChangedById = actor.Id;
            run.LastChangedByName = actor.DisplayName;
            HistoryWriter.Add(db, HistoryEntityType.InventoryRun, id, HistoryEvent.Reopened, actor, now, InventoryHistory.Reopened(revalued));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: id);
        }, cancellationToken);
    }

    /// <summary>The create transaction: the location lock, the checks, then the run and its history entry.</summary>
    internal static async Task<Outcome> CreateAsync(KilianDbContext db, InventoryRunInput requested, CurrentUser actor, DateTimeOffset now, ShopClock shop, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            // The location row lock serialises creates and changes for one location, so the checks below hold until commit.
            var location = await db.LockAsync<StockLocation>(requested.LocationId, cancellationToken);
            if (location is null)
            {
                return LocationConflict("notFound");
            }

            if (!location.IsActive)
            {
                return LocationConflict("inactive");
            }

            if (await RunExistsRefusal(db, requested.LocationId, null, cancellationToken) is { } exists)
            {
                return new Outcome(exists, "runExists");
            }

            if (await DateNotAfterBookedRefusal(db, requested.LocationId, requested.InventoryDate, cancellationToken) is { } notAfter)
            {
                return new Outcome(notAfter, "dateNotAfterBooked");
            }

            var run = new InventoryRun
            {
                LocationId = requested.LocationId,
                InventoryDate = requested.InventoryDate,
                CutoffAt = shop.CutoffFor(requested.InventoryDate),
                Status = InventoryStatus.Open,
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };
            db.InventoryRuns.Add(run);
            HistoryWriter.Add(db, HistoryEntityType.InventoryRun, run.Id, HistoryEvent.Created, actor, now,
                InventoryHistory.Created(new LocationRef(location.Id, location.Name, location.IsActive), requested.InventoryDate));

            try
            {
                // One SaveChanges is one transaction: the run and its history entry exist together or not at all.
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return new Outcome(await RunExistsRefusal(db, requested.LocationId, null, cancellationToken) ?? DomainRefusal.Conflict("runExists"), "runExists");
            }

            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: run.Id);
        }, cancellationToken);
    }

    /// <summary>The change transaction: the run lock, the ETag under it, then the location lock and the checks.</summary>
    internal static async Task<Outcome> UpdateAsync(KilianDbContext db, Guid id, InventoryRunInput requested, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, DateTimeOffset now, ShopClock shop, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(DomainRefusal.NotFound());
            }

            if (!rowVersionIsCurrent(run.RowVersion))
            {
                return new Outcome(DomainRefusal.PreconditionFailed());
            }

            if (run.Status == InventoryStatus.Booked)
            {
                return Refuse("booked");
            }

            var locationChanged = run.LocationId != requested.LocationId;
            var dateChanged = run.InventoryDate != requested.InventoryDate;
            if (!locationChanged && !dateChanged)
            {
                // Nothing changes: no write, no history entry, the same ETag.
                return new Outcome(null, RunId: id, Changed: false);
            }

            // Location and date are fixed once a count exists (spec FR-004, data-model "locked").
            if (await db.InventoryEntries.AnyAsync(e => e.RunId == id, cancellationToken))
            {
                var fields = new List<string>();
                if (locationChanged)
                {
                    fields.Add("locationId");
                }

                if (dateChanged)
                {
                    fields.Add("inventoryDate");
                }

                return Refuse("locked", new Dictionary<string, object?> { ["fields"] = fields });
            }

            var location = await db.LockAsync<StockLocation>(requested.LocationId, cancellationToken);
            if (location is null)
            {
                return LocationConflict("notFound");
            }

            if (!location.IsActive)
            {
                return LocationConflict("inactive");
            }

            if (locationChanged && await RunExistsRefusal(db, requested.LocationId, id, cancellationToken) is { } exists)
            {
                return new Outcome(exists, "runExists");
            }

            if (await DateNotAfterBookedRefusal(db, requested.LocationId, requested.InventoryDate, cancellationToken) is { } notAfter)
            {
                return new Outcome(notAfter, "dateNotAfterBooked");
            }

            var previous = await InventoryQuery.LocationAsync(db, run.LocationId, cancellationToken);
            var changes = InventoryHistory.Changed(
                previous,
                run.InventoryDate,
                new LocationRef(location.Id, location.Name, location.IsActive),
                requested.InventoryDate);

            run.LocationId = requested.LocationId;
            run.InventoryDate = requested.InventoryDate;
            run.CutoffAt = shop.CutoffFor(requested.InventoryDate);
            run.LastChangedAt = now;
            run.LastChangedById = actor.Id;
            run.LastChangedByName = actor.DisplayName;
            HistoryWriter.Add(db, HistoryEntityType.InventoryRun, id, HistoryEvent.Changed, actor, now, changes);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new Outcome(DomainRefusal.PreconditionFailed());
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return new Outcome(await RunExistsRefusal(db, requested.LocationId, id, cancellationToken) ?? DomainRefusal.Conflict("runExists"), "runExists");
            }

            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: id);
        }, cancellationToken);
    }

    /// <summary>The delete transaction: the run lock, the ETag under it, then the run goes when it has no entries and is not booked.</summary>
    internal static async Task<Outcome> DeleteAsync(KilianDbContext db, Guid id, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(DomainRefusal.NotFound());
            }

            if (!rowVersionIsCurrent(run.RowVersion))
            {
                return new Outcome(DomainRefusal.PreconditionFailed());
            }

            if (run.Status == InventoryStatus.Booked)
            {
                return Refuse("booked");
            }

            var count = await db.InventoryEntries.CountAsync(e => e.RunId == id, cancellationToken);
            if (count > 0)
            {
                return Refuse("hasEntries", new Dictionary<string, object?> { ["count"] = count });
            }

            // The history entries have no foreign key, so they stay; the run goes with its (no) entries and booking lines.
            HistoryWriter.Add(db, HistoryEntityType.InventoryRun, id, HistoryEvent.Deleted, actor, now, []);
            db.InventoryRuns.Remove(run);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: id);
        }, cancellationToken);
    }
}
