using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.StockLocations;

/// <summary>
/// Stock location endpoints (<c>/api/stock-locations</c>; US1; FR-002–FR-006; research R4, R5, R7). Deactivation locks the
/// location row (<see cref="RowLocks"/>) and refuses while an active register uses it (<c>usedByRegisters</c>) or any article has stock there; deletion refuses while a movement refers to it
/// (<c>inUse</c>) or an inventory run does (<c>hasInventoryRuns</c>, any status).
/// </summary>
public static class StockLocationEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.StockLocations";

    public static IEndpointRouteBuilder MapStockLocations(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/stock-locations");

        group.MapGet("/", ListStockLocations)
            .WithName("listStockLocations")
            .WithSummary("All locations, any status, by name")
            .Produces<StockLocationResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.StockLocationsView);

        // The body is read by hand (see the vendor endpoints): a typed body parameter would change route matching.
        group.MapPost("/", CreateStockLocation)
            .WithName("createStockLocation")
            .WithSummary("Add an active location")
            .Produces<StockLocationDetails>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(NameInput)))
            .RequireAuthorization(Permissions.StockLocationsManage);

        group.MapGet("/{id:guid}", GetStockLocation)
            .WithName("getStockLocation")
            .WithSummary("One location with when (and, for managers, by whom) it was created and last changed")
            .Produces<StockLocationDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.StockLocationsView);

        group.MapPut("/{id:guid}", RenameStockLocation)
            .WithName("updateStockLocation")
            .WithSummary("Rename")
            .Produces<StockLocationDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(NameInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockLocationsManage);

        group.MapPut("/{id:guid}/active", SetStockLocationActive)
            .WithName("setStockLocationActive")
            .WithSummary("Deactivate (`false`) or reactivate (`true`) a location; deactivating is refused while any article has stock there")
            .Produces<StockLocationDetails>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockLocationsManage);

        group.MapDelete("/{id:guid}", DeleteStockLocation)
            .WithName("deleteStockLocation")
            .WithSummary("Permanently delete a location that no movement or inventory run refers to")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockLocationsManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.StockLocation, id, db, cancellationToken))
            .WithName("getStockLocationHistory")
            .WithSummary("All history entries of a location, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.StockLocationsManage);

        return endpoints;
    }

    private static async Task<IResult> ListStockLocations(KilianDbContext db, CancellationToken cancellationToken)
    {
        // The column collation is case-insensitive, so the database sorts "Keller" and "keller" together.
        var locations = await db.StockLocations.AsNoTracking().OrderBy(l => l.Name).ToListAsync(cancellationToken);
        return Results.Ok(locations.Select(StockLocationResponse.From));
    }

    private static async Task<IResult> GetStockLocation(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var location = await db.StockLocations.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (location is null)
        {
            return Preconditions.NotFound();
        }

        var body = await DetailsAsync(location, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> CreateStockLocation(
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

        var input = await ReadNameAsync(request, cancellationToken);
        if (input is null)
        {
            return JsonBody.InvalidBody();
        }

        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var logger = loggers.CreateLogger(LoggerName);
        if (await db.StockLocations.AnyAsync(l => l.Name == name, cancellationToken))
        {
            return DuplicateName(logger, name);
        }

        var location = new StockLocation { Name = name };
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.StockLocations.Add(location);
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.StockLocation,
            EntityId = location.Id,
            Event = HistoryEvent.Created,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(StockLocationHistory.Created(location), HistoryEndpoints.Json),
        });

        try
        {
            // One SaveChanges is one transaction: the location and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return DuplicateName(logger, name);
        }

        logger.LogInformation("StockLocation {StockLocationId} {Event}", location.Id, HistoryEvent.Created);

        var body = await DetailsAsync(location, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/stock-locations/{location.Id}", body);
    }

    private static async Task<IResult> RenameStockLocation(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var location = await db.StockLocations.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        var request = context.Request;
        if (location is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, location.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        var input = await ReadNameAsync(request, cancellationToken);
        if (input is null)
        {
            return JsonBody.InvalidBody();
        }

        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var logger = loggers.CreateLogger(LoggerName);
        var changes = StockLocationHistory.Renamed(location.Name, name);
        if (changes.Count == 0)
        {
            // Nothing happened: no write, no history entry, same ETag.
            return await OkAsync(location, context, db, loggers, cancellationToken);
        }

        if (await db.StockLocations.AnyAsync(l => l.Id != id && l.Name == name, cancellationToken))
        {
            return DuplicateName(logger, name);
        }

        location.Name = name;
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.StockLocation,
            EntityId = location.Id,
            Event = HistoryEvent.Changed,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.StockLocations.AsNoTracking().AnyAsync(l => l.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return DuplicateName(logger, name);
        }

        logger.LogInformation("StockLocation {StockLocationId} {Event}", id, HistoryEvent.Changed);

        var body = await DetailsAsync(location, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> SetStockLocationActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(() => SetActiveInTransaction(id, context, db, time, loggers, cancellationToken));
    }

    /// <summary>
    /// Locks the location row first, so a concurrent finalize that locks it (research R6) either finishes before this
    /// check or waits for the deactivation. Refusals roll the transaction back; nothing is written.
    /// </summary>
    private static async Task<IResult> SetActiveInTransaction(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var location = await db.LockAsync<StockLocation>(id, cancellationToken);
        var request = context.Request;
        if (location is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, location.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await ReadActiveAsync(request, cancellationToken) is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        var logger = loggers.CreateLogger(LoggerName);
        if (location.IsActive == isActive)
        {
            // Nothing happened: no write, no history entry, same ETag.
            return await OkAsync(location, context, db, loggers, cancellationToken);
        }

        if (!isActive)
        {
            // The location row is locked: a register created on or moved to it in parallel waits, and one that committed before is seen here.
            var registerNames = await db.Registers.AsNoTracking()
                .Where(r => r.LocationId == id && r.IsActive)
                .OrderBy(r => r.Name)
                .Select(r => r.Name)
                .ToListAsync(cancellationToken);
            if (registerNames.Count > 0)
            {
                logger.LogInformation("StockLocation {StockLocationId} {Event} refused, {Code}", id, HistoryEvent.Deactivated, "usedByRegisters");
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = "usedByRegisters", ["names"] = registerNames });
            }

            var articles = await CountArticlesWithStockAsync(db, id, cancellationToken);
            if (articles > 0)
            {
                logger.LogInformation("StockLocation {StockLocationId} {Event} refused, {Code}", id, HistoryEvent.Deactivated, "hasStock");
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = "hasStock", ["count"] = articles });
            }
        }

        var changes = isActive ? StockLocationHistory.Reactivated() : StockLocationHistory.Deactivated();
        var storedEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
        location.IsActive = isActive;
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.StockLocation,
            EntityId = location.Id,
            Event = storedEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.StockLocations.AsNoTracking().AnyAsync(l => l.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("StockLocation {StockLocationId} {Event}", id, storedEvent);

        var body = await DetailsAsync(location, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> DeleteStockLocation(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var location = await db.LockAsync<StockLocation>(id, cancellationToken);
            if (location is null)
            {
                return Preconditions.NotFound();
            }

            if (Preconditions.Check(context.Request, location.RowVersion) is { } refusal)
            {
                return refusal;
            }

            var logger = loggers.CreateLogger(LoggerName);
            if (await ReferenceRefusal(db, logger, id, HistoryEvent.Deleted, cancellationToken) is { } referenced)
            {
                return referenced;
            }

            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            db.HistoryEntries.Add(new HistoryEntry
            {
                EntityType = HistoryEntityType.StockLocation,
                EntityId = location.Id,
                Event = HistoryEvent.Deleted,
                OccurredAt = time.GetUtcNow(),
                ActorId = actor.Id,
                ActorName = actor.DisplayName,
                Changes = JsonSerializer.Serialize(StockLocationHistory.Deleted(location), HistoryEndpoints.Json),
            });
            db.StockLocations.Remove(location);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await db.StockLocations.AsNoTracking().AnyAsync(l => l.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // A movement or a run referred to the location between the count and the delete: the foreign key refuses and nothing is written.
                db.ChangeTracker.Clear();
                if (await ReferenceRefusal(db, logger, id, HistoryEvent.Deleted, cancellationToken) is { } raced)
                {
                    return raced;
                }

                throw;
            }

            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("StockLocation {StockLocationId} {Event}", id, HistoryEvent.Deleted);
            return Results.NoContent();
        });
    }

    /// <summary>Articles whose stock at the location is not zero (the ledger sum per article, from the indexed view).</summary>
    private static Task<int> CountArticlesWithStockAsync(KilianDbContext db, Guid locationId, CancellationToken cancellationToken) =>
        db.ArticleLocationStocks.CountAsync(s => s.LocationId == locationId && s.Quantity != 0, cancellationToken);

    private static async Task<StockLocationDetails> DetailsAsync(
        StockLocation location,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.StockLocationsManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.StockLocation, location.Id, showActor, cancellationToken);
        return StockLocationDetails.From(StockLocationResponse.From(location), created, lastChanged);
    }

    /// <summary>200 with the details and their ETag, for a request that changed nothing.</summary>
    private static async Task<IResult> OkAsync(
        StockLocation location,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var body = await DetailsAsync(location, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    /// <summary>
    /// The refusal of a delete while the location is referred to: movements (<c>inUse</c>) first, then inventory runs of the location
    /// (<c>hasInventoryRuns</c>, any status). <c>null</c> when nothing refers to it.
    /// </summary>
    private static async Task<IResult?> ReferenceRefusal(KilianDbContext db, ILogger logger, Guid id, HistoryEvent @event, CancellationToken cancellationToken)
    {
        // Registers (any status) and movements both make the location "in use".
        var movements = await MovementReferences.CountForLocation(db, id, cancellationToken)
            + await db.Registers.AsNoTracking().CountAsync(r => r.LocationId == id, cancellationToken);
        if (movements > 0)
        {
            return InUse(logger, id, @event, movements);
        }

        var runs = await db.InventoryRuns.AsNoTracking().CountAsync(r => r.LocationId == id, cancellationToken);
        return runs > 0 ? HasInventoryRuns(logger, id, @event, runs) : null;
    }

    private static IResult InUse(ILogger logger, Guid id, HistoryEvent @event, int count)
    {
        logger.LogInformation("StockLocation {StockLocationId} {Event} refused, {Code}", id, @event, "inUse");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "inUse", ["count"] = count });
    }

    /// <summary>409 <c>hasInventoryRuns</c> with the number of inventory runs of the location, any status (contract <c>MasterDataRefusal</c>).</summary>
    private static IResult HasInventoryRuns(ILogger logger, Guid id, HistoryEvent @event, int count)
    {
        logger.LogInformation("StockLocation {StockLocationId} {Event} refused, {Code}", id, @event, "hasInventoryRuns");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasInventoryRuns", ["count"] = count });
    }

    private static IResult DuplicateName(ILogger logger, string name)
    {
        logger.LogInformation("StockLocation refused, {Code}", "duplicate");
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["name"] = ["duplicate"] },
            statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>Returns <c>null</c> when the body is not a JSON object.</summary>
    private static async Task<NameInput?> ReadNameAsync(HttpRequest request, CancellationToken cancellationToken) =>
        await JsonBody.ReadObjectAsync(request, cancellationToken) is { } root
            ? new NameInput(JsonBody.GetString(root, "name"))
            : null;

    /// <summary>Returns <c>isActive</c>, or <c>null</c> when the body is not a JSON object or the property is missing or not a boolean.</summary>
    private static async Task<bool?> ReadActiveAsync(HttpRequest request, CancellationToken cancellationToken) =>
        await JsonBody.ReadObjectAsync(request, cancellationToken) is { } root ? JsonBody.GetBoolean(root, "isActive") : null;
}
