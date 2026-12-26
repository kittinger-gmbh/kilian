using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// Stock movement endpoints (<c>/api/stock-movements</c>, contracts/openapi.yaml, research R4, R6, R8). A draft is saved as a whole
/// document; the server writes only the differences and records them in the history, merged into the caller's open entry when it is
/// younger than 60 seconds. Every write runs in one transaction that first locks the movement, then the vendor, then the locations
/// that are chosen or changed (lock order: movement, vendor, articles, locations; see <see cref="MovementFinalizer"/>).
/// </summary>
public static class StockMovementEndpoints
{
    /// <summary>Request size limit of the movement bodies (research R4).</summary>
    public const int MaxBodyBytes = 512 * 1024;

    /// <summary>Request size limit of saving a revert draft: an inventory booking can have thousands of lines (research R8).</summary>
    public const int MaxRevertBodyBytes = 4 * 1024 * 1024;

    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Stock";

    public static IEndpointRouteBuilder MapStockMovements(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/stock-movements");

        group.MapGet("/", ListMovements)
            .WithName("listStockMovements")
            .WithSummary("Open drafts and one page of finalized movements")
            .Produces<StockMovementList>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.StockMovementsView);

        group.MapGet("/open-count", OpenCount)
            .WithName("getOpenStockMovementCount")
            .WithSummary("Number of drafts, for the start tile")
            .Produces<OpenMovementCount>()
            .RequireAuthorization(Permissions.StockMovementsView);

        group.MapPost("/", CreateMovement)
            .WithName("createStockMovement")
            .WithSummary("Start a draft")
            .Produces<MovementResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(StockMovementCreate)))
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapGet("/{id:guid}", GetMovement)
            .WithName("getStockMovement")
            .WithSummary("One movement with its lines")
            .Produces<MovementResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.StockMovementsView);

        group.MapPut("/{id:guid}", SaveMovement)
            .WithName("saveStockMovement")
            .WithSummary("Autosave the whole draft")
            .Produces<MovementResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<MovementResponse>(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRevertBodyBytes), new JsonRequestBodyDocumentation(typeof(StockMovementDocument)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapDelete("/{id:guid}", DiscardMovement)
            .WithName("discardStockMovement")
            .WithSummary("Discard a draft")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<MovementResponse>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapPost("/{id:guid}/finalize", FinalizeMovement)
            .WithTags("MovementFinalizer")
            .WithName("finalizeStockMovement")
            .WithSummary("Book the draft into stock")
            .Produces<MovementResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<MovementResponse>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapPost("/{id:guid}/revert", RevertMovement)
            .WithName("revertStockMovement")
            .WithSummary("Create the \"Storno\" correction draft")
            .Produces<MovementResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.StockMovement, id, db, cancellationToken))
            .WithName("getStockMovementHistory")
            .WithSummary("All history entries of a movement, newest first; also for discarded drafts")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.StockMovementsView);

        return endpoints;
    }

    // ------------------------------------------------------------------ preconditions and answers

    /// <summary>
    /// The 404, 428 and 412 refusals in this order (research R7) from a fresh read; <c>null</c> when the request may go on. A 412 carries
    /// the current movement as body so the client can show it (<c>MovementPreconditionFailed</c>).
    /// </summary>
    private static async Task<IResult?> CheckPreconditions(HttpContext context, KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var rowVersion = await db.StockMovements.AsNoTracking().Where(m => m.Id == id).Select(m => m.RowVersion).FirstOrDefaultAsync(cancellationToken);
        return await WithCurrentMovement(context, db, id, Preconditions.Check(context.Request, rowVersion), cancellationToken);
    }

    /// <summary>Replaces a plain 412 by the 412 with the current movement; every other refusal stays as it is.</summary>
    private static async Task<IResult?> WithCurrentMovement(HttpContext context, KilianDbContext db, Guid id, IResult? refusal, CancellationToken cancellationToken)
    {
        if (refusal is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status412PreconditionFailed })
        {
            return refusal;
        }

        db.ChangeTracker.Clear();
        if (await MovementResponse.ReadAsync(db, id, cancellationToken) is not { } current)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = current.Etag;
        return Results.Json(current, statusCode: StatusCodes.Status412PreconditionFailed);
    }

    /// <summary>The 200 answer: the movement as stored now, with its ETag header.</summary>
    private static async Task<IResult> Ok(HttpContext context, KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        if (await MovementResponse.ReadAsync(db, id, cancellationToken) is not { } body)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    /// <summary><c>POST /api/stock-movements/{id}/finalize</c>: the HTTP side of <see cref="MovementFinalizer.FinalizeAsync"/>.</summary>
    private static async Task<IResult> FinalizeMovement(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger("Kilian.Api.Stock");
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await MovementFinalizer.FinalizeAsync(id, rowVersion => Preconditions.Check(context.Request, rowVersion) is null, actor, now, db, cancellationToken);
        if (outcome.Refusal is { } refused)
        {
            StockLog.Refused(logger, id, HistoryEvent.Finalized, refused);
            var result = refused.ToResult();
            return await WithCurrentMovement(context, db, id, result, cancellationToken) ?? result;
        }

        StockLog.Action(logger, id, outcome.Type, outcome.LineCount, HistoryEvent.Finalized);
        return await Ok(context, db, id, cancellationToken);
    }

    // ------------------------------------------------------------------ read

    private static async Task<IResult> GetMovement(Guid id, HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        if (await MovementResponse.ReadAsync(db, id, cancellationToken) is not { } body)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> ListMovements(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var query = MovementQuery.Parse(context.Request.Query);
        if (!query.IsValid)
        {
            return Results.ValidationProblem(query.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        return Results.Ok(await MovementPage.ReadAsync(db, query.Criteria, cancellationToken));
    }

    private static async Task<IResult> OpenCount(KilianDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await StockMovementQueries.OpenCountAsync(db, cancellationToken));

    // ------------------------------------------------------------------ create

    private static async Task<IResult> CreateMovement(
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

        if (MovementDocument.ParseType(root) is not { } type || !MovementDocument.IsSupported(type))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["type"] = [root.TryGetProperty("type", out _) ? "invalidValue" : "required"],
            });
        }

        var parsed = MovementDocument.Parse(root, type);
        if (!parsed.IsValid)
        {
            return Results.ValidationProblem(parsed.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        var document = parsed.Document;
        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await StockMovementService.CreateAsync(db, type, document, actor, now, cancellationToken);

        if (outcome.Refusal is { } refused)
        {
            logger.LogInformation("StockMovement {Event} refused, {Code}", HistoryEvent.Created, refused.Code);
            return refused.ToResult();
        }

        if (outcome.Conflicts is { } conflicts)
        {
            StockLog.Refused(logger, null, HistoryEvent.Created, MovementRules.DescribeConflicts(conflicts));
            return Results.ValidationProblem(conflicts, statusCode: StatusCodes.Status409Conflict);
        }

        db.ChangeTracker.Clear();
        var body = (await MovementResponse.ReadAsync(db, outcome.Id!.Value, cancellationToken))!;
        StockLog.Action(logger, body.Id, type, document.Lines.Count, HistoryEvent.Created);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/stock-movements/{body.Id}", body);
    }

    // ------------------------------------------------------------------ save

    private static async Task<IResult> SaveMovement(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R7): existence, If-Match presence, If-Match value, state, then the body.
        if (await CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var stored = await db.StockMovements.AsNoTracking().Where(m => m.Id == id).Select(m => new { m.Type, m.Status, m.RevertsMovementId }).FirstAsync(cancellationToken);
        if (stored.Status != MovementStatus.Draft)
        {
            return DomainRefusal.Conflict("notDraft").ToResult();
        }

        // Only a revert draft may carry the lines of a large inventory booking: up to the original's line count and a 4 MB body (research R8).
        var maxLines = MovementDocument.MaxLines;
        if (stored.RevertsMovementId is { } revertedId)
        {
            var originalLines = await db.StockMovementLines.AsNoTracking().CountAsync(l => l.MovementId == revertedId, cancellationToken);
            maxLines = Math.Max(maxLines, originalLines);
        }
        else
        {
            // The endpoint limit is the larger one; any other draft keeps the 512 KB of research R4.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
            {
                sizeFeature.MaxRequestBodySize = MaxBodyBytes;
            }

            if (context.Request.ContentLength > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
        }

        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var parsed = MovementDocument.Parse(root, stored.Type, maxLines);
        if (!parsed.IsValid)
        {
            return Results.ValidationProblem(parsed.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        var document = parsed.Document;
        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await StockMovementService.SaveAsync(db, id, document, rowVersion => Preconditions.Check(request, rowVersion) is null, actor, now, cancellationToken);

        if (outcome.Refusal is { } refused)
        {
            StockLog.Refused(logger, id, HistoryEvent.Changed, refused);
            var result = refused.ToResult();
            return await WithCurrentMovement(context, db, id, result, cancellationToken) ?? result;
        }

        if (outcome.Conflicts is { } conflicts)
        {
            StockLog.Refused(logger, id, HistoryEvent.Changed, MovementRules.DescribeConflicts(conflicts));
            return Results.ValidationProblem(conflicts, statusCode: StatusCodes.Status409Conflict);
        }

        StockLog.Action(logger, id, stored.Type, document.Lines.Count, HistoryEvent.Changed);
        return await Ok(context, db, id, cancellationToken);
    }

    // ------------------------------------------------------------------ discard

    private static async Task<IResult> DiscardMovement(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await StockMovementService.DiscardAsync(db, id, rowVersion => Preconditions.Check(context.Request, rowVersion) is null, actor, now, cancellationToken);

        if (outcome.Refusal is { } refused)
        {
            StockLog.Refused(logger, id, HistoryEvent.Deleted, refused);
            var result = refused.ToResult();
            return await WithCurrentMovement(context, db, id, result, cancellationToken) ?? result;
        }

        if (outcome.Deleted is { } deleted)
        {
            StockLog.Action(logger, deleted.Id, deleted.Type, outcome.DeletedLines, HistoryEvent.Deleted);
        }

        return Results.NoContent();
    }

    // ------------------------------------------------------------------ revert

    /// <summary><c>POST …/{id}/revert</c> (research R7): the HTTP side of <see cref="StockMovementService.RevertAsync"/>.</summary>
    private static async Task<IResult> RevertMovement(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await StockMovementService.RevertAsync(db, id, actor, now, cancellationToken);

        if (outcome.Raced)
        {
            db.ChangeTracker.Clear();
            StockLog.Refused(logger, id, HistoryEvent.Created, "alreadyReverted");
            return (await StockMovementQueries.ExistingRevertAsync(db, id, cancellationToken) is { } raced
                ? StockMovementService.AlreadyReverted(raced)
                : DomainRefusal.Conflict("alreadyReverted")).ToResult();
        }

        if (outcome.Refusal is { } refused)
        {
            StockLog.Refused(logger, id, HistoryEvent.Created, refused);
            return refused.ToResult();
        }

        db.ChangeTracker.Clear();
        var body = (await MovementResponse.ReadAsync(db, outcome.Id!.Value, cancellationToken))!;
        StockLog.Action(logger, body.Id, MovementType.Correction, outcome.LineCount, HistoryEvent.Created);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/stock-movements/{body.Id}", body);
    }
}
