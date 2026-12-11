using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.DiscountLevels;

/// <summary>
/// Discount level endpoints (feature 015, US3; FR-017, FR-021, FR-049, research R12). Reads need <c>discountLevels.view</c> (User and
/// Admin); writes need <c>discountLevels.manage</c> (Admin). Concurrency as the vendor endpoints: <c>If-Match</c> missing → 428, stale → 412.
/// Also the delete (guard <c>discountLevelInUse</c> with <c>customerCount</c>, FR-020) and <c>PUT /{id}/default</c> (FR-018).
/// </summary>
public static class DiscountLevelEndpoints
{
    public const int MaxBodyBytes = JsonBody.MaxBytes;

    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.DiscountLevels";

    public static IEndpointRouteBuilder MapDiscountLevels(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/discount-levels");

        group.MapGet("/", ListDiscountLevels)
            .WithName("listDiscountLevels")
            .WithSummary("All discount levels by name, with the number of customers using each")
            .Produces<DiscountLevelResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DiscountLevelsView);

        // The body is read by hand (see POST /api/vendors): a typed body parameter would add a content-type route constraint.
        group.MapPost("/", CreateDiscountLevel)
            .WithName("createDiscountLevel")
            .WithSummary("Create a level (FR-017); it is never the default on creation")
            .Produces<DiscountLevelResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(DiscountLevelInput)))
            .RequireAuthorization(Permissions.DiscountLevelsManage);

        group.MapGet("/{id:guid}", GetDiscountLevel)
            .WithName("getDiscountLevel")
            .WithSummary("One discount level with the number of customers using it and its created and last-changed stamps")
            .Produces<DiscountLevelResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.DiscountLevelsView);

        group.MapPut("/{id:guid}", UpdateDiscountLevel)
            .WithName("updateDiscountLevel")
            .WithSummary("Change name or percentage; open sales keep their snapshot, completed sales are unchanged")
            .Produces<DiscountLevelResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(DiscountLevelInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.DiscountLevelsManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.DiscountLevel, id, db, cancellationToken))
            .WithName("getDiscountLevelHistory")
            .WithSummary("All history entries of a discount level, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.DiscountLevelsView);

        group.MapPut("/{id:guid}/default", SetDefault)
            .WithName("setDefaultDiscountLevel")
            .WithSummary("Mark this level as default (true) or clear the mark (false); at most one default (FR-018)")
            .Produces<DiscountLevelResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(DefaultInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.DiscountLevelsManage);

        group.MapDelete("/{id:guid}", DeleteDiscountLevel)
            .WithName("deleteDiscountLevel")
            .WithSummary("Delete a level no customer uses (FR-020)")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.DiscountLevelsManage);

        return endpoints;
    }

    private static async Task<IResult> ListDiscountLevels(HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        // Sorted and counted in the database (one count per level, research R9); the stamps come from one read of the level history.
        var rows = await db.DiscountLevels.AsNoTracking()
            .OrderBy(l => l.Name)
            .Select(l => new { Level = l, Customers = db.Customers.Count(c => c.DiscountLevelId == l.Id) })
            .ToListAsync(cancellationToken);
        var stamps = await ReadAllStamps(db, ShowActor(context, loggers), cancellationToken);
        return Results.Ok(rows.Select(row =>
        {
            var (created, changed) = stamps.GetValueOrDefault(row.Level.Id, (Fallback, Fallback));
            return DiscountLevelResponse.From(row.Level, row.Customers, created, changed);
        }));
    }

    private static async Task<IResult> GetDiscountLevel(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var level = await db.DiscountLevels.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (level is null)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = ETags.Format(level.RowVersion);
        return Results.Ok(await ViewOf(db, level, ShowActor(context, loggers), cancellationToken));
    }

    private static async Task<IResult> CreateDiscountLevel(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = DiscountLevelInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        if (await db.DiscountLevels.AnyAsync(l => l.Name == name, cancellationToken))
        {
            return DuplicateName();
        }

        var level = new DiscountLevel { Name = name, Percent = input.Percent!.Value };
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.DiscountLevels.Add(level);
        db.HistoryEntries.Add(NewEntry(time, level.Id, HistoryEvent.Created, actor, DiscountLevelHistory.Created(level)));
        try
        {
            // One SaveChanges is one transaction: the level and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            return DuplicateName();
        }

        loggers.CreateLogger(LogCategory).LogInformation("DiscountLevel {DiscountLevelId} {Event}", level.Id, HistoryEvent.Created);

        context.Response.Headers.ETag = ETags.Format(level.RowVersion);
        var body = await ViewOf(db, level, ShowActor(context, loggers), cancellationToken);
        return Results.Created($"/api/discount-levels/{level.Id}", body);
    }

    private static async Task<IResult> UpdateDiscountLevel(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var level = await db.DiscountLevels.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        var request = context.Request;
        if (level is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, level.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = DiscountLevelInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var before = new DiscountLevel { Id = level.Id, Name = level.Name, Percent = level.Percent, IsDefault = level.IsDefault };
        level.Name = input.TrimmedName!;
        level.Percent = input.Percent!.Value;
        var changes = DiscountLevelHistory.Changed(before, level);
        if (changes.Count == 0)
        {
            // Nothing happened: no write, no history entry, same ETag.
            context.Response.Headers.ETag = ETags.Format(level.RowVersion);
            return Results.Ok(await ViewOf(db, level, ShowActor(context, loggers), cancellationToken));
        }

        if (await db.DiscountLevels.AnyAsync(l => l.Id != id && l.Name == level.Name, cancellationToken))
        {
            return DuplicateName();
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(NewEntry(time, id, HistoryEvent.Changed, actor, changes));
        try
        {
            // One SaveChanges is one transaction: the level row and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.DiscountLevels.AsNoTracking().AnyAsync(l => l.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            return DuplicateName();
        }

        loggers.CreateLogger(LogCategory).LogInformation("DiscountLevel {DiscountLevelId} {Event}", id, HistoryEvent.Changed);

        context.Response.Headers.ETag = ETags.Format(level.RowVersion);
        return Results.Ok(await ViewOf(db, level, ShowActor(context, loggers), cancellationToken));
    }

    /// <summary>Request body of <c>PUT /{id}/default</c>, for the OpenAPI document only.</summary>
    private sealed record DefaultInput(bool IsDefault);

    /// <summary>
    /// Marks or clears the default (FR-018). Every writer of the default mark (this endpoint and the delete) first takes the application lock
    /// <c>discountLevelDefault</c>, so the old mark is cleared, saved and the new one set in one serialised transaction; the filtered unique
    /// index <c>UX_DiscountLevels_OneDefault</c> stays the backstop. Lock order: application lock, then the level row.
    /// </summary>
    private static async Task<IResult> SetDefault(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var request = context.Request;
        var current = await db.DiscountLevels.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (Preconditions.Check(request, current?.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        if (JsonBody.GetBoolean(root, "isDefault") is not { } wanted)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isDefault"] = ["required"] });
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var logger = loggers.CreateLogger(LogCategory);
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync<(IResult? Result, DiscountLevel? Level)>(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await LockDefaultMarkAsync(db, cancellationToken);

            var level = await db.LockAsync<DiscountLevel>(id, cancellationToken);
            if (Preconditions.Check(request, level?.RowVersion) is { } stale)
            {
                return (stale, null);
            }

            if (level!.IsDefault == wanted)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return (null, level);
            }

            if (wanted)
            {
                // Clear the previous default first and save it, so the unique index never sees two marks.
                foreach (var previous in await db.DiscountLevels.Where(l => l.IsDefault && l.Id != id).ToListAsync(cancellationToken))
                {
                    previous.IsDefault = false;
                    db.HistoryEntries.Add(NewEntry(time, previous.Id, HistoryEvent.Changed, actor, DefaultChange(previous, wasDefault: true)));
                }

                await db.SaveChangesAsync(cancellationToken);
            }

            db.HistoryEntries.Add(NewEntry(time, id, HistoryEvent.Changed, actor, DefaultChange(level, wasDefault: level.IsDefault)));
            level.IsDefault = wanted;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("DiscountLevel {DiscountLevelId} {Event} isDefault={IsDefault}", id, HistoryEvent.Changed, wanted);
            return (null, level);
        });

        if (outcome.Result is not null)
        {
            return outcome.Result;
        }

        context.Response.Headers.ETag = ETags.Format(outcome.Level!.RowVersion);
        return Results.Ok(await ViewOf(db, outcome.Level, ShowActor(context, loggers), cancellationToken));
    }

    /// <summary>The <c>isDefault</c> change of <paramref name="level"/> from <paramref name="wasDefault"/> to the opposite.</summary>
    private static IReadOnlyList<HistoryChange> DefaultChange(DiscountLevel level, bool wasDefault) =>
        DiscountLevelHistory.DefaultChanged(
            new DiscountLevel { Id = level.Id, Name = level.Name, Percent = level.Percent, IsDefault = wasDefault },
            new DiscountLevel { Id = level.Id, Name = level.Name, Percent = level.Percent, IsDefault = !wasDefault });

    /// <summary>Takes the transaction-scoped application lock that serialises every write of the default mark and every delete.</summary>
    private static async Task LockDefaultMarkAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        var result = new Microsoft.Data.SqlClient.SqlParameter("@result", System.Data.SqlDbType.Int) { Direction = System.Data.ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = 'discountLevelDefault', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000",
            [result],
            cancellationToken);
        if (result.Value is not int code || code < 0)
        {
            throw new InvalidOperationException("The discount level default lock could not be taken (sp_getapplock returned " + result.Value + ").");
        }
    }

    private static async Task<IResult> DeleteDiscountLevel(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value; then the guard (FR-020).
        var request = context.Request;
        var current = await db.DiscountLevels.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (Preconditions.Check(request, current?.RowVersion) is { } early)
        {
            return early;
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var logger = loggers.CreateLogger(LogCategory);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await LockDefaultMarkAsync(db, cancellationToken);

            var level = await db.LockAsync<DiscountLevel>(id, cancellationToken);
            if (Preconditions.Check(request, level?.RowVersion) is { } refusal)
            {
                return refusal;
            }

            var customers = await db.Customers.AsNoTracking().CountAsync(c => c.DiscountLevelId == id, cancellationToken);
            if (customers > 0)
            {
                return InUse(logger, id, customers);
            }

            db.HistoryEntries.Add(NewEntry(time, id, HistoryEvent.Deleted, actor, DiscountLevelHistory.Deleted(level!)));
            db.DiscountLevels.Remove(level!);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // A customer was given the level between the count and the delete: the foreign key refuses it and nothing is written.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                var count = await db.Customers.AsNoTracking().CountAsync(c => c.DiscountLevelId == id, cancellationToken);
                if (count == 0)
                {
                    throw;
                }

                return InUse(logger, id, count);
            }

            logger.LogInformation("DiscountLevel {DiscountLevelId} {Event}", id, HistoryEvent.Deleted);
            return Results.NoContent();
        });
    }

    private static IResult InUse(ILogger logger, Guid id, int customers)
    {
        logger.LogInformation("DiscountLevel {DiscountLevelId} {Event} refused, {Code}", id, HistoryEvent.Deleted, "discountLevelInUse");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "discountLevelInUse", ["customerCount"] = customers });
    }

    private static readonly ChangeStamp Fallback = new(DateTimeOffset.UnixEpoch, null);

    /// <summary>Whether the caller may see who changed a level: the holders of <c>discountLevels.manage</c> (as the vendor endpoints).</summary>
    private static bool ShowActor(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.DiscountLevelsManage);

    /// <summary>The response of one level with its customer count and its stamps.</summary>
    private static async Task<DiscountLevelResponse> ViewOf(KilianDbContext db, DiscountLevel level, bool showActor, CancellationToken cancellationToken)
    {
        var customers = await db.Customers.AsNoTracking().CountAsync(c => c.DiscountLevelId == level.Id, cancellationToken);
        var (created, changed) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.DiscountLevel, level.Id, showActor, cancellationToken);
        return DiscountLevelResponse.From(level, customers, created, changed);
    }

    /// <summary>The oldest and the newest stamp of every level with history, in one read (the list).</summary>
    private static async Task<Dictionary<Guid, (ChangeStamp Created, ChangeStamp Changed)>> ReadAllStamps(
        KilianDbContext db,
        bool showActor,
        CancellationToken cancellationToken)
    {
        var entries = await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == HistoryEntityType.DiscountLevel)
            .Select(e => new { e.EntityId, e.Id, e.OccurredAt, e.ActorName })
            .ToListAsync(cancellationToken);
        return entries.GroupBy(e => e.EntityId).ToDictionary(
            group => group.Key,
            group =>
            {
                var oldest = group.MinBy(e => (e.OccurredAt, e.Id))!;
                var newest = group.MaxBy(e => (e.OccurredAt, e.Id))!;
                return (Stamp(oldest.OccurredAt, oldest.ActorName, showActor), Stamp(newest.OccurredAt, newest.ActorName, showActor));
            });
    }

    private static ChangeStamp Stamp(DateTimeOffset at, string? by, bool showActor) => new(at, showActor ? by : null);

    private static HistoryEntry NewEntry(TimeProvider time, Guid id, HistoryEvent historyEvent, CurrentUser actor, IReadOnlyList<HistoryChange> changes) =>
        new()
        {
            EntityType = HistoryEntityType.DiscountLevel,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };

    private static IResult DuplicateName() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["duplicate"] });
}
