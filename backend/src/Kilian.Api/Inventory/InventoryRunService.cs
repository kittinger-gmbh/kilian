using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using static Kilian.Api.Inventory.InventoryRunQueries;

namespace Kilian.Api.Inventory;

/// <summary>
/// The rules shared by the write endpoints of the inventory runs: the preconditions (404, 428, 412 with the current run), the end of a
/// write (log and answer), and the 409 refusals. The transactions take the run row lock first, then the location, as before the split.
/// </summary>
internal static class InventoryRunService
{
    /// <summary>What a transaction produced: a refusal (with its code for the log), or the run it wrote.</summary>
    internal sealed record Outcome(IResult? Refusal, string? Code = null, Guid? RunId = null, bool Changed = true);

    /// <summary>
    /// The 404, 428 and 412 refusals of a write from a fresh read (research R4); <c>null</c> when the request may go on. A 412 carries the
    /// current run as body.
    /// </summary>
    internal static async Task<IResult?> CheckPreconditions(HttpContext context, KilianDbContext db, Guid id, TimeProvider time, ShopClock shop, CancellationToken cancellationToken)
    {
        var rowVersion = await db.InventoryRuns.AsNoTracking().Where(r => r.Id == id).Select(r => r.RowVersion).FirstOrDefaultAsync(cancellationToken);
        return await WithCurrentRun(context, db, id, Preconditions.Check(context.Request, rowVersion), time, shop, cancellationToken);
    }

    /// <summary>Replaces a plain 412 by the 412 with the current run; every other refusal stays as it is.</summary>
    internal static async Task<IResult?> WithCurrentRun(HttpContext context, KilianDbContext db, Guid id, IResult? refusal, TimeProvider time, ShopClock shop, CancellationToken cancellationToken)
    {
        if (refusal is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status412PreconditionFailed })
        {
            return refusal;
        }

        if (await ReadDetailsAsync(db, id, showActor: true, time, shop, cancellationToken) is not { } current)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = current.Etag;
        return Results.Json(current, statusCode: StatusCodes.Status412PreconditionFailed);
    }

    /// <summary>
    /// The end of a write: a refusal is logged with its code and answered (412 with the current run); a success is logged and answered with
    /// the run as stored now and its ETag. <paramref name="historyEvent"/> is <c>null</c> when nothing was written (no log line).
    /// </summary>
    internal static async Task<IResult> FinishWrite(
        HttpContext context,
        KilianDbContext db,
        ILogger logger,
        Guid id,
        Outcome outcome,
        HistoryEvent? historyEvent,
        TimeProvider time,
        ShopClock shop,
        CancellationToken cancellationToken)
    {
        if (outcome.Refusal is { } refusal)
        {
            if (outcome.Code is { } code && historyEvent is { } refusedEvent)
            {
                InventoryLog.Refused(logger, id, refusedEvent, code);
            }

            return await WithCurrentRun(context, db, id, refusal, time, shop, cancellationToken) ?? refusal;
        }

        var details = (await ReadDetailsAsync(db, id, showActor: true, time, shop, cancellationToken))!;
        if (outcome.Changed && historyEvent is { } written)
        {
            InventoryLog.Action(logger, id, written, await CountEntriesAsync(db, id, cancellationToken), details.ArticleCount);
        }

        context.Response.Headers.ETag = details.Etag;
        return Results.Ok(details);
    }

    internal static async Task<int> CountEntriesAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.InventoryEntries.CountAsync(e => e.RunId == id, cancellationToken);

    /// <summary>409 <c>runExists</c> with the unbooked run of the location (other than <paramref name="exceptRunId"/>); <c>null</c> when none.</summary>
    internal static async Task<IResult?> RunExistsRefusal(KilianDbContext db, Guid locationId, Guid? exceptRunId, CancellationToken cancellationToken)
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
        return Refusal("runExists", new Dictionary<string, object?> { ["run"] = runs.GetValueOrDefault(runId.Value) });
    }

    /// <summary>409 <c>dateNotAfterBooked</c> when a booked run of the location has the same or a later Stichtag; <c>null</c> when fine.</summary>
    internal static async Task<IResult?> DateNotAfterBookedRefusal(KilianDbContext db, Guid locationId, DateOnly inventoryDate, CancellationToken cancellationToken)
    {
        var lastBooked = await db.InventoryRuns.AsNoTracking()
            .Where(r => r.LocationId == locationId && r.Status == InventoryStatus.Booked)
            .OrderByDescending(r => r.InventoryDate)
            .Select(r => (DateOnly?)r.InventoryDate)
            .FirstOrDefaultAsync(cancellationToken);
        return lastBooked is { } date && inventoryDate <= date
            ? Refusal("dateNotAfterBooked", new Dictionary<string, object?> { ["lastBookedDate"] = date })
            : null;
    }

    /// <summary>A 409 refusal with a <c>code</c> and optional members (the <c>InventoryRefusal</c> schema).</summary>
    internal static IResult Refusal(string code, IReadOnlyDictionary<string, object?>? members = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in members ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: extensions);
    }

    internal static Outcome Refuse(string code, IReadOnlyDictionary<string, object?>? members = null) => new(Refusal(code, members), code);

    /// <summary>A 409 validation problem for the location field (<c>notFound</c> or <c>inactive</c>).</summary>
    internal static IResult LocationConflict(string code) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["locationId"] = [code] }, statusCode: StatusCodes.Status409Conflict);

    /// <summary>The close transaction: the run lock, the ETag under it, then Open to Closed from the day after the Stichtag on.</summary>
    internal static async Task<Outcome> CloseAsync(KilianDbContext db, Guid id, HttpRequest request, CurrentUser actor, DateTimeOffset now, ShopClock shop, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(request, run.RowVersion) is { } stale)
            {
                return new Outcome(stale);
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
    internal static async Task<Outcome> ReopenAsync(KilianDbContext db, Guid id, HttpRequest request, CurrentUser actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(request, run.RowVersion) is { } stale)
            {
                return new Outcome(stale);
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
}
