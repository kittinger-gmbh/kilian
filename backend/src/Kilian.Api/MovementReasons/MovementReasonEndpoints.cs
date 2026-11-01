using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.MovementReasons;

/// <summary>
/// Movement reason endpoints (<c>/api/movement-reasons</c>; US1; FR-007, FR-008; research R4, R5). The four seeded reasons are fixed:
/// every change, status change and delete of one is refused with <c>fixedReason</c> before any other check. Deleting a reason
/// that a movement uses is refused with <c>inUse</c>.
/// </summary>
public static class MovementReasonEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.MovementReasons";

    public static IEndpointRouteBuilder MapMovementReasons(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/movement-reasons");

        group.MapGet("/", ListMovementReasons)
            .WithName("listMovementReasons")
            .WithSummary("All reasons, any status, by name")
            .Produces<MovementReasonResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.MovementReasonsView);

        group.MapPost("/", CreateMovementReason)
            .WithName("createMovementReason")
            .WithSummary("Add an active reason")
            .Produces<MovementReasonDetails>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(MovementReasonInput)))
            .RequireAuthorization(Permissions.MovementReasonsManage);

        group.MapGet("/{id:guid}", GetMovementReason)
            .WithName("getMovementReason")
            .WithSummary("One reason with when (and, for managers, by whom) it was created and last changed")
            .Produces<MovementReasonDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.MovementReasonsView);

        group.MapPut("/{id:guid}", UpdateMovementReason)
            .WithName("updateMovementReason")
            .WithSummary("Rename and set the correction direction; a fixed reason is refused with fixedReason")
            .Produces<MovementReasonDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(MovementReasonInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.MovementReasonsManage);

        group.MapPut("/{id:guid}/active", SetMovementReasonActive)
            .WithName("setMovementReasonActive")
            .WithSummary("Deactivate (`false`) or reactivate (`true`) a reason; a fixed reason is refused with fixedReason")
            .Produces<MovementReasonDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.MovementReasonsManage);

        group.MapDelete("/{id:guid}", DeleteMovementReason)
            .WithName("deleteMovementReason")
            .WithSummary("Permanently delete a reason that no movement uses; a fixed reason is refused with fixedReason")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.MovementReasonsManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.MovementReason, id, db, cancellationToken))
            .WithName("getMovementReasonHistory")
            .WithSummary("All history entries of a reason, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.MovementReasonsManage);

        return endpoints;
    }

    private static async Task<IResult> ListMovementReasons(KilianDbContext db, CancellationToken cancellationToken)
    {
        var reasons = await db.MovementReasons.AsNoTracking().OrderBy(r => r.Name).ToListAsync(cancellationToken);
        return Results.Ok(reasons.Select(MovementReasonResponse.From));
    }

    private static async Task<IResult> GetMovementReason(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var reason = await db.MovementReasons.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reason is null)
        {
            return Preconditions.NotFound();
        }

        var body = await DetailsAsync(reason, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> CreateMovementReason(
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

        var input = await ReadInputAsync(request, cancellationToken);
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
        if (await db.MovementReasons.AnyAsync(r => r.Name == name, cancellationToken))
        {
            return DuplicateName(logger, name);
        }

        var reason = new MovementReason { Name = name, CorrectionDirection = input.Direction ?? CorrectionDirection.Both };
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.MovementReasons.Add(reason);
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.MovementReason,
            EntityId = reason.Id,
            Event = HistoryEvent.Created,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(MovementReasonHistory.Created(reason), HistoryEndpoints.Json),
        });

        try
        {
            // One SaveChanges is one transaction: the reason and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return DuplicateName(logger, name);
        }

        logger.LogInformation("MovementReason {MovementReasonId} {Event}", reason.Id, HistoryEvent.Created);

        var body = await DetailsAsync(reason, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/movement-reasons/{reason.Id}", body);
    }

    private static async Task<IResult> UpdateMovementReason(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4, data-model): existence, fixed reason, If-Match presence and value, then the body.
        var reason = await db.MovementReasons.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        var request = context.Request;
        var logger = loggers.CreateLogger(LoggerName);
        if (reason is null)
        {
            return Preconditions.NotFound();
        }

        if (FixedRefusal(reason, logger) is { } fixedRefusal)
        {
            return fixedRefusal;
        }

        if (Preconditions.Check(request, reason.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        var input = await ReadInputAsync(request, cancellationToken);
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
        var direction = input.Direction ?? reason.CorrectionDirection;
        var changes = MovementReasonHistory.Edited(reason.Name, reason.CorrectionDirection, name, direction);
        if (changes.Count == 0)
        {
            return await OkAsync(reason, context, db, loggers, cancellationToken);
        }

        if (await db.MovementReasons.AnyAsync(r => r.Id != id && r.Name == name, cancellationToken))
        {
            return DuplicateName(logger, name);
        }

        reason.Name = name;
        reason.CorrectionDirection = direction;
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.MovementReason,
            EntityId = reason.Id,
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
            return await db.MovementReasons.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return DuplicateName(logger, name);
        }

        logger.LogInformation("MovementReason {MovementReasonId} {Event}", id, HistoryEvent.Changed);
        return await OkAsync(reason, context, db, loggers, cancellationToken);
    }

    private static async Task<IResult> SetMovementReasonActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var reason = await db.MovementReasons.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        var request = context.Request;
        var logger = loggers.CreateLogger(LoggerName);
        if (reason is null)
        {
            return Preconditions.NotFound();
        }

        if (FixedRefusal(reason, logger) is { } fixedRefusal)
        {
            return fixedRefusal;
        }

        if (Preconditions.Check(request, reason.RowVersion) is { } refusal)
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

        if (reason.IsActive == isActive)
        {
            return await OkAsync(reason, context, db, loggers, cancellationToken);
        }

        var changes = isActive ? MovementReasonHistory.Reactivated() : MovementReasonHistory.Deactivated();
        var storedEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
        reason.IsActive = isActive;
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.MovementReason,
            EntityId = reason.Id,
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
            return await db.MovementReasons.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }

        logger.LogInformation("MovementReason {MovementReasonId} {Event}", id, storedEvent);
        return await OkAsync(reason, context, db, loggers, cancellationToken);
    }

    private static async Task<IResult> DeleteMovementReason(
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
            var reason = await db.MovementReasons.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
            var logger = loggers.CreateLogger(LoggerName);
            if (reason is null)
            {
                return Preconditions.NotFound();
            }

            if (FixedRefusal(reason, logger) is { } fixedRefusal)
            {
                return fixedRefusal;
            }

            if (Preconditions.Check(context.Request, reason.RowVersion) is { } refusal)
            {
                return refusal;
            }

            var movements = await MovementReferences.CountForReason(db, id, cancellationToken);
            if (movements > 0)
            {
                return InUse(logger, id, movements);
            }

            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            db.HistoryEntries.Add(new HistoryEntry
            {
                EntityType = HistoryEntityType.MovementReason,
                EntityId = reason.Id,
                Event = HistoryEvent.Deleted,
                OccurredAt = time.GetUtcNow(),
                ActorId = actor.Id,
                ActorName = actor.DisplayName,
                Changes = JsonSerializer.Serialize(MovementReasonHistory.Deleted(reason), HistoryEndpoints.Json),
            });
            db.MovementReasons.Remove(reason);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await db.MovementReasons.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // A movement took the reason between the count and the delete: the foreign key refuses and nothing is written.
                db.ChangeTracker.Clear();
                var count = await MovementReferences.CountForReason(db, id, cancellationToken);
                if (count == 0)
                {
                    throw;
                }

                return InUse(logger, id, count);
            }

            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("MovementReason {MovementReasonId} {Event}", id, HistoryEvent.Deleted);
            return Results.NoContent();
        });
    }

    /// <summary>A seeded reason is refused with <c>fixedReason</c>; <c>null</c> for reasons the Admin created.</summary>
    private static IResult? FixedRefusal(MovementReason reason, ILogger logger)
    {
        if (reason.FixedKind is null)
        {
            return null;
        }

        logger.LogInformation("MovementReason {MovementReasonId} refused, {Code}", reason.Id, "fixedReason");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "fixedReason" });
    }

    private static async Task<IResult> OkAsync(
        MovementReason reason,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var body = await DetailsAsync(reason, context, db, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<MovementReasonDetails> DetailsAsync(
        MovementReason reason,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.MovementReasonsManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.MovementReason, reason.Id, showActor, cancellationToken);
        return MovementReasonDetails.From(MovementReasonResponse.From(reason), created, lastChanged);
    }

    private static IResult InUse(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("MovementReason {MovementReasonId} {Event} refused, {Code}", id, HistoryEvent.Deleted, "inUse");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "inUse", ["count"] = count });
    }

    private static IResult DuplicateName(ILogger logger, string name)
    {
        logger.LogInformation("MovementReason refused, {Code}", "duplicate");
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["name"] = ["duplicate"] },
            statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>Returns <c>null</c> when the body is not a JSON object.</summary>
    private static async Task<MovementReasonInput?> ReadInputAsync(HttpRequest request, CancellationToken cancellationToken) =>
        await JsonBody.ReadObjectAsync(request, cancellationToken) is { } root
            ? new MovementReasonInput(JsonBody.GetString(root, "name"), JsonBody.GetString(root, "correctionDirection"))
            : null;

    /// <summary>Returns <c>isActive</c>, or <c>null</c> when the body is not a JSON object or the property is missing or not a boolean.</summary>
    private static async Task<bool?> ReadActiveAsync(HttpRequest request, CancellationToken cancellationToken) =>
        await JsonBody.ReadObjectAsync(request, cancellationToken) is { } root ? JsonBody.GetBoolean(root, "isActive") : null;
}
