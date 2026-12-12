using System.Globalization;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using static Kilian.Api.Inventory.InventoryRunQueries;
using static Kilian.Api.Inventory.InventoryRunService;

namespace Kilian.Api.Inventory;

/// <summary>
/// Inventory run endpoints (<c>/api/inventory-runs</c>, contracts/openapi.yaml, research R4): the list and the details (Users see open
/// runs only), create and change, delete, close and reopen, and the history. Every write runs in one transaction that first locks the run
/// (<see cref="RowLocks"/>), then the location it moves to, so a concurrent entry or booking cannot see a half-changed run. Preconditions
/// follow <see cref="Preconditions"/>: the item (404), <c>If-Match</c> (428), the ETag (412 with the current run). Refusals are 409 with a
/// <c>code</c>; field errors of the location (<c>notFound</c>, <c>inactive</c>) are 409 validation problems.
/// </summary>
public static class InventoryRunEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Inventory";

    public static IEndpointRouteBuilder MapInventoryRuns(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/inventory-runs");

        group.MapGet("/", ListRuns)
            .WithName("listInventoryRuns")
            .WithSummary("Inventory runs, newest inventory date first")
            .Produces<InventoryRunResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.InventoryView);

        group.MapPost("/", CreateRun)
            .WithName("createInventoryRun")
            .WithSummary("Start an open run for a location and date")
            .Produces<InventoryRunDetails>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(InventoryRunInput)))
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapGet("/{id:guid}", GetRun)
            .WithName("getInventoryRun")
            .WithSummary("One run; a closed or booked run needs inventory.manage")
            .Produces<InventoryRunDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.InventoryView);

        group.MapPut("/{id:guid}", UpdateRun)
            .WithName("updateInventoryRun")
            .WithSummary("Change location and date")
            .Produces<InventoryRunDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<InventoryRunDetails>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(InventoryRunInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapDelete("/{id:guid}", DeleteRun)
            .WithName("deleteInventoryRun")
            .WithSummary("Delete a run without entries that is not booked")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<InventoryRunDetails>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapPost("/{id:guid}/close", CloseRun)
            .WithName("closeInventoryRun")
            .WithSummary("Close an open run from the day after its Stichtag on")
            .Produces<InventoryRunDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<InventoryRunDetails>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapPost("/{id:guid}/reopen", ReopenRun)
            .WithName("reopenInventoryRun")
            .WithSummary("Reopen a closed run")
            .Produces<InventoryRunDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<InventoryRunDetails>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapGet("/{id:guid}/revaluation", GetRevaluation)
            .WithName("getInventoryRevaluationPreview")
            .WithSummary("Valuations that reopening would change")
            .Produces<RevaluationPreviewResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapPost("/{id:guid}/book", BookRun)
            .WithTags("InventoryBooking")
            .WithName("bookInventoryRun")
            .WithSummary("Book the differences (\"Differenzen ausbuchen\")")
            .Produces<InventoryRunDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<InventoryRunDetails>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapGet("/{id:guid}/evaluation", GetEvaluation)
            .WithName("getInventoryEvaluation")
            .WithSummary("Counted against recorded stock, filtered and paged")
            .Produces<InventoryEvaluationResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(new QueryDocumentation([
                new QueryParameter("view", JsonSchemaType.String, "all (default), differences or missing."),
                new QueryParameter("article", JsonSchemaType.String, "Contained in name or manufacturer number (at most 200 characters)."),
                new QueryParameter("vendorId", JsonSchemaType.String, "Vendor id."),
                new QueryParameter("calculationFactor", JsonSchemaType.Number, "Calculation factor."),
                new QueryParameter("valueBasis", JsonSchemaType.String, "valuation or buyingPrice."),
                new QueryParameter("stockFrom", JsonSchemaType.Number, "Stock, lower bound."),
                new QueryParameter("stockTo", JsonSchemaType.Number, "Stock, upper bound."),
                new QueryParameter("countedFrom", JsonSchemaType.Number, "Counted, lower bound."),
                new QueryParameter("countedTo", JsonSchemaType.Number, "Counted, upper bound."),
                new QueryParameter("differenceFrom", JsonSchemaType.Number, "Difference, lower bound."),
                new QueryParameter("differenceTo", JsonSchemaType.Number, "Difference, upper bound."),
                new QueryParameter("sort", JsonSchemaType.String, "Column to order the filtered rows by: article, vendor, factor, value, stock, counted or difference. Absent = vendor, then article name. Ties fall back to that order."),
                new QueryParameter("dir", JsonSchemaType.String, "Direction of `sort`: asc (default) or desc; ignored without `sort`."),
                new QueryParameter("page", JsonSchemaType.Integer, "Page number from 1 (50 rows per page)."),
            ]))
            .RequireAuthorization(Permissions.InventoryView);

        group.MapGet("/{id:guid}/booking-preview", GetBookingPreview)
            .WithName("getInventoryBookingPreview")
            .WithSummary("What booking the closed run would do now: the differences, their value change and the negative stock")
            .Produces<BookingPreviewResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .RequireAuthorization(Permissions.InventoryManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.InventoryRun, id, db, cancellationToken))
            .WithName("getInventoryRunHistory")
            .WithSummary("All history entries of a run, newest first; also for deleted runs")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.InventoryManage);

        return endpoints;
    }


    // ------------------------------------------------------------------ list and details

    private static async Task<IResult> ListRuns(HttpContext context, KilianDbContext db, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var manage = CanManage(context, loggers);
        var query = db.InventoryRuns.AsNoTracking()
            .Join(db.StockLocations.AsNoTracking(), r => r.LocationId, l => l.Id, (r, l) => new { Run = r, Location = l });
        if (!manage)
        {
            query = query.Where(x => x.Run.Status == InventoryStatus.Open);
        }

        var rows = await query.OrderByDescending(x => x.Run.InventoryDate).ThenBy(x => x.Location.Name)
            .ToListAsync(cancellationToken);
        var totals = await InventoryQuery.TotalsAsync(db, rows.Select(x => x.Run.Id), cancellationToken);

        return Results.Ok(rows.Select(x => InventoryRunResponse.From(
            x.Run,
            new LocationRef(x.Location.Id, x.Location.Name, x.Location.IsActive),
            totals.GetValueOrDefault(x.Run.Id, InventoryTotals.None),
            shop)));
    }

    private static async Task<IResult> GetRun(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var manage = CanManage(context, loggers);
        var details = await ReadDetailsAsync(db, id, manage, time, shop, cancellationToken);

        // Users see open runs only; a closed or booked run is missing for them, not forbidden.
        if (details is null || (!manage && details.Status != InventoryStatusNames.Of(InventoryStatus.Open)))
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = details.Etag;
        return Results.Ok(details);
    }


    // ------------------------------------------------------------------ evaluation

    private static async Task<IResult> GetRevaluation(Guid id, KilianDbContext db, CancellationToken cancellationToken)
    {
        var run = await db.InventoryRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        return run is null ? Preconditions.NotFound() : Results.Ok(await Valuation.PreviewAsync(db, run, cancellationToken));
    }

    private static async Task<IResult> GetEvaluation(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ILoggerFactory loggers, ShopClock shop, CancellationToken cancellationToken)
    {
        var manage = CanManage(context, loggers);
        var run = await db.InventoryRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

        // Users see open runs only; a closed or booked run is missing for them, not forbidden.
        if (run is null || (!manage && run.Status != InventoryStatus.Open))
        {
            return Preconditions.NotFound();
        }

        if (!TryReadEvaluationQuery(context.Request.Query, out var criteria, out var page, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var now = time.GetUtcNow();
        var passed = now >= run.CutoffAt;
        if (run.Status == InventoryStatus.Booked)
        {
            return Results.Ok(await FrozenEvaluationAsync(db, run, criteria, page, shop, cancellationToken));
        }

        var (articles, stock, counted) = await OpenEvaluationInputAsync(db, run, passed, cancellationToken);

        var result = InventoryEvaluation.Compute(articles, stock, counted, criteria, page);
        var stockAt = shop.ToShopTime(passed ? run.CutoffAt - TimeSpan.FromTicks(1) : now);
        return Results.Ok(InventoryEvaluationResponse.From(result, stockAt, !passed, frozen: false));
    }


    // ------------------------------------------------------------------ booking preview

    /// <summary>
    /// What <c>bookInventoryRun</c> would do now (research R8): the rows with a difference, their value change and the articles whose booked
    /// decrease would go below 0. Open runs are not closed yet (409 <c>notClosed</c>); a booked run has its preview in its movement (409 <c>booked</c>).
    /// </summary>
    private static async Task<IResult> GetBookingPreview(Guid id, KilianDbContext db, CancellationToken cancellationToken)
    {
        var run = await db.InventoryRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null)
        {
            return Preconditions.NotFound();
        }

        if (run.Status == InventoryStatus.Open)
        {
            return DomainRefusal.Conflict("notClosed").ToResult();
        }

        if (run.Status == InventoryStatus.Booked)
        {
            return DomainRefusal.Conflict("booked").ToResult();
        }

        return Results.Ok((await InventoryBooking.PreviewAsync(db, run, cancellationToken)).Preview);
    }


    // ------------------------------------------------------------------ create

    private static async Task<IResult> CreateRun(HttpContext context, KilianDbContext db, TimeProvider time, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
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

        if (!InventoryRunInput.TryRead(root, out var input, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var requested = input!;

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await CreateAsync(db, requested, actor, now, shop, cancellationToken);

        if (outcome.Answer is { } refusal)
        {
            InventoryLog.Refused(logger, null, HistoryEvent.Created, outcome.Code!);
            return refusal;
        }

        var id = outcome.RunId!.Value;
        var details = (await ReadDetailsAsync(db, id, showActor: true, time, shop, cancellationToken))!;
        InventoryLog.Action(logger, id, HistoryEvent.Created, 0, 0);
        context.Response.Headers.ETag = details.Etag;
        return Results.Created($"/api/inventory-runs/{id}", details);
    }

    // ------------------------------------------------------------------ change

    private static async Task<IResult> UpdateRun(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        if (await CheckPreconditions(context, db, id, time, shop, cancellationToken) is { } preconditionRefusal)
        {
            return preconditionRefusal;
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

        if (!InventoryRunInput.TryRead(root, out var input, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var requested = input!;

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await UpdateAsync(db, id, requested, rowVersion => Preconditions.Check(request, rowVersion) is null, actor, now, shop, cancellationToken);

        return await FinishWrite(context, db, logger, id, outcome, HistoryEvent.Changed, time, shop, cancellationToken);
    }

    // ------------------------------------------------------------------ delete

    private static async Task<IResult> DeleteRun(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, time, shop, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await DeleteAsync(db, id, rowVersion => Preconditions.Check(context.Request, rowVersion) is null, actor, now, cancellationToken);

        if (outcome.Answer is { } refused)
        {
            InventoryLog.Refused(logger, id, HistoryEvent.Deleted, outcome.Code!);
            return await WithCurrentRun(context, db, id, refused, time, shop, cancellationToken) ?? refused;
        }

        InventoryLog.Action(logger, id, HistoryEvent.Deleted, 0, 0);
        return Results.NoContent();
    }

    // ------------------------------------------------------------------ close and reopen

    private static async Task<IResult> CloseRun(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, time, shop, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await CloseAsync(db, id, rowVersion => Preconditions.Check(context.Request, rowVersion) is null, actor, now, shop, cancellationToken);

        return await FinishWrite(context, db, logger, id, outcome, HistoryEvent.Closed, time, shop, cancellationToken);
    }

    private static async Task<IResult> ReopenRun(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ShopClock shop, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, time, shop, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await ReopenAsync(db, id, rowVersion => Preconditions.Check(context.Request, rowVersion) is null, actor, now, cancellationToken);

        return await FinishWrite(context, db, logger, id, outcome, HistoryEvent.Reopened, time, shop, cancellationToken);
    }

    // ------------------------------------------------------------------ shared pieces

    /// <summary><c>POST /api/inventory-runs/{id}/book</c>: the HTTP side of <see cref="InventoryBooking.BookAsync"/>.</summary>
    private static async Task<IResult> BookRun(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ShopClock shop,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, time, shop, cancellationToken) is { } refusal)
        {
            return refusal;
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

        if (!InventoryBooking.TryReadBody(root, out var expected, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var logger = loggers.CreateLogger("Kilian.Api.Inventory");
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var booked = await InventoryBooking.BookAsync(id, expected!, rowVersion => Preconditions.Check(request, rowVersion) is null, actor, now, shop, db, cancellationToken);
        var outcome = booked.Refusal is { } refused
            ? new Outcome(refused, refused.Kind == RefusalKind.Conflict ? refused.Code : null)
            : new Outcome(null, RunId: id);
        return await FinishWrite(context, db, logger, id, outcome, HistoryEvent.Booked, time, shop, cancellationToken);
    }


    private static bool CanManage(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.InventoryManage);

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
        if (outcome.Answer is { } refusal)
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
}
