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

    /// <summary>What a transaction produced: a refusal (with its code for the log), or the run it wrote.</summary>
    internal sealed record Outcome(IResult? Refusal, string? Code = null, Guid? RunId = null, bool Changed = true);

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

    private static async Task<InventoryRunDetails?> ReadDetailsAsync(KilianDbContext db, Guid id, bool showActor, TimeProvider time, ShopClock shop, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var run = await db.InventoryRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null)
        {
            return null;
        }

        var location = await InventoryQuery.LocationAsync(db, run.LocationId, cancellationToken);
        var totals = (await InventoryQuery.TotalsAsync(db, [id], cancellationToken)).GetValueOrDefault(id, InventoryTotals.None);
        MovementRef? movement = null;
        if (run.MovementId is { } movementId)
        {
            var row = await db.StockMovements.AsNoTracking().Where(m => m.Id == movementId)
                .Select(m => new { m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt, m.InventoryRunId })
                .FirstOrDefaultAsync(cancellationToken);
            if (row is not null)
            {
                var runRef = (await InventoryRunRef.LoadAsync(db, [row.InventoryRunId], cancellationToken)).GetValueOrDefault(run.Id);
                movement = MovementRef.Of(row.Id, row.Type, row.Status, row.CreatedAt, row.EffectiveAt, runRef);
            }
        }

        return InventoryRunDetails.From(run, location, totals, movement, showActor, time.GetUtcNow(), shop);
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

    /// <summary>
    /// The inputs of the evaluation of a run that is not booked (research R2, R7): the stock at min(now, Stichzeitpunkt) of the location, the
    /// counts of the run and the article data of their union.
    /// </summary>
    internal static async Task<(IReadOnlyList<EvaluationArticle> Articles, IReadOnlyList<StockSum> Stock, IReadOnlyList<CountedSum> Counted)> OpenEvaluationInputAsync(
        KilianDbContext db,
        InventoryRun run,
        bool passed,
        CancellationToken cancellationToken)
    {
        // Stock at min(now, Stichzeitpunkt) (research R2): before the cutoff every ledger row counts (nothing is effective in the future), so
        // the maintained per-location sums of the indexed view are enough; from the cutoff on the ledger rows before it are summed.
        List<StockSum> stock;
        if (passed)
        {
            var cutoff = run.CutoffAt;
            stock = (await db.StockEntries.AsNoTracking()
                    .Where(e => e.LocationId == run.LocationId && e.EffectiveAt < cutoff)
                    .GroupBy(e => e.ArticleId)
                    .Select(g => new { ArticleId = g.Key, Stock = g.Sum(e => e.Delta) })
                    .ToListAsync(cancellationToken))
                .Where(s => s.Stock != 0)
                .Select(s => new StockSum(s.ArticleId, s.Stock))
                .ToList();
        }
        else
        {
            stock = (await db.ArticleLocationStocks.AsNoTracking()
                    .Where(s => s.LocationId == run.LocationId && s.Quantity != 0)
                    .Select(s => new { s.ArticleId, s.Quantity })
                    .ToListAsync(cancellationToken))
                .Select(s => new StockSum(s.ArticleId, s.Quantity))
                .ToList();
        }

        var counted = (await db.InventoryEntries.AsNoTracking()
                .Where(e => e.RunId == run.Id)
                .GroupBy(e => new { e.ArticleId, e.Valuation, e.IsValuationAdjusted })
                .Select(g => new { g.Key.ArticleId, Valuation = g.Key.Valuation, IsAdjusted = g.Key.IsValuationAdjusted, Counted = g.Sum(e => e.Quantity), Value = g.Sum(e => e.Quantity * e.Valuation) })
                .ToListAsync(cancellationToken))
            .Select(c => new CountedSum(c.ArticleId, c.Valuation, c.IsAdjusted, c.Counted, c.Value))
            .ToList();

        var wanted = stock.Select(s => s.ArticleId).Concat(counted.Select(c => c.ArticleId)).ToHashSet();

        // The article data is read with semi-joins against the run's own entries and the location's ledger instead of an id list (a list
        // becomes OPENJSON with a bad cardinality estimate); the superset is narrowed to the wanted articles in memory. Only the columns
        // shown are read.
        var runId = run.Id;
        var locationId = run.LocationId;
        var candidates = passed
            ? db.Articles.Where(a =>
                db.InventoryEntries.Any(e => e.RunId == runId && e.ArticleId == a.Id)
                // A pair has a view row exactly when it has ledger rows; the view is far smaller than the location's ledger.
                || db.ArticleLocationStocks.Any(s => s.LocationId == locationId && s.ArticleId == a.Id))
            : db.Articles.Where(a =>
                db.InventoryEntries.Any(e => e.RunId == runId && e.ArticleId == a.Id)
                || db.ArticleLocationStocks.Any(s => s.LocationId == locationId && s.ArticleId == a.Id && s.Quantity != 0));
        var articles = (await candidates.AsNoTracking()
                .Select(a => new EvaluationArticle(a.Id, a.Name, a.ManufacturerNumber, a.IsActive, a.VendorId, a.Vendor!.Name, a.Vendor.CalculationFactor, a.Valuation, a.BuyingPrice, new List<string>()))
                .ToListAsync(cancellationToken))
            .Where(a => wanted.Contains(a.Id))
            .ToList();

        var eansByArticle = (await db.ArticleEans.AsNoTracking()
            .Where(e => candidates.Any(a => a.Id == e.ArticleId))
            .Select(e => new { e.ArticleId, e.Ean, e.IsMain, e.AddedOrder })
            .ToListAsync(cancellationToken))
            .Where(e => wanted.Contains(e.ArticleId))
            .GroupBy(e => e.ArticleId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.OrderByDescending(e => e.IsMain).ThenBy(e => e.AddedOrder).Select(e => e.Ean).ToList());
        articles = articles.Select(a => a with { Eans = eansByArticle.GetValueOrDefault(a.Id) ?? [] }).ToList();

        return (articles, stock, counted);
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
            return Refusal("notClosed");
        }

        if (run.Status == InventoryStatus.Booked)
        {
            return Refusal("booked");
        }

        return Results.Ok((await InventoryBooking.PreviewAsync(db, run, cancellationToken)).Preview);
    }

    /// <summary>
    /// The ledger deltas of the given articles at the run's location from the Stichzeitpunkt on, in one query ordered by effective time and id
    /// (research R8). An article without later movements has no entry.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<decimal>>> LaterDeltasAsync(
        KilianDbContext db,
        InventoryRun run,
        IReadOnlyList<Guid> articleIds,
        CancellationToken cancellationToken)
    {
        var byArticle = new Dictionary<Guid, IReadOnlyList<decimal>>();
        if (articleIds.Count == 0)
        {
            return byArticle;
        }

        var deltas = await db.StockEntries.AsNoTracking()
            .Where(e => e.LocationId == run.LocationId && e.EffectiveAt >= run.CutoffAt && articleIds.Contains(e.ArticleId))
            .OrderBy(e => e.EffectiveAt).ThenBy(e => e.Id)
            .Select(e => new { e.ArticleId, e.Delta })
            .ToListAsync(cancellationToken);
        foreach (var group in deltas.GroupBy(d => d.ArticleId))
        {
            byArticle[group.Key] = group.Select(d => d.Delta).ToList();
        }

        return byArticle;
    }

    /// <summary>A booked run: the frozen booking lines (research R9) go through the same view, filters and paging.</summary>
    private static async Task<InventoryEvaluationResponse> FrozenEvaluationAsync(KilianDbContext db, InventoryRun run, EvaluationCriteria criteria, int page, ShopClock shop, CancellationToken cancellationToken)
    {
        var lines = await db.InventoryBookingLines.AsNoTracking().Include(l => l.Valuations).Where(l => l.RunId == run.Id).ToListAsync(cancellationToken);
        var articles = lines.Select(l => new EvaluationArticle(
            l.ArticleId,
            l.ArticleName,
            l.ManufacturerNumber,
            true,
            l.VendorId ?? Guid.Empty,
            l.VendorName,
            l.CalculationFactor,
            l.ValueBasis == ValueBasis.Valuation ? l.UnitValue : null,
            l.ValueBasis == ValueBasis.Valuation ? 0m : l.UnitValue,
            l.Eans.Length == 0 ? [] : l.Eans.Split(','))).ToList();
        var stock = lines.Select(l => new StockSum(l.ArticleId, l.StockBefore)).ToList();
        var counted = lines.SelectMany(l => l.Valuations.OrderBy(v => v.Position).Select(v => new CountedSum(l.ArticleId, v.UnitValue, v.IsAdjusted, v.Counted, v.CountedValue))).ToList();

        var result = InventoryEvaluation.Compute(articles, stock, counted, criteria, page);
        return InventoryEvaluationResponse.From(result, shop.ToShopTime(run.CutoffAt - TimeSpan.FromTicks(1)), false, frozen: true);
    }

    /// <summary>Reads view, filters and page; every field that cannot be read or that is out of range is refused with its code.</summary>
    private static bool TryReadEvaluationQuery(IQueryCollection query, out EvaluationCriteria criteria, out int page, out Dictionary<string, string[]> errors)
    {
        var found = new Dictionary<string, string[]>();
        errors = found;
        var view = EvaluationView.All;
        var text = query["view"].ToString();
        if (text.Length > 0)
        {
            switch (text)
            {
                case "all": break;
                case "differences": view = EvaluationView.Differences; break;
                case "missing": view = EvaluationView.Missing; break;
                default: found["view"] = ["invalidValue"]; break;
            }
        }

        Guid? vendorId = null;
        text = query["vendorId"].ToString();
        if (text.Length > 0)
        {
            if (Guid.TryParse(text, out var parsed))
            {
                vendorId = parsed;
            }
            else
            {
                found["vendorId"] = ["invalidValue"];
            }
        }

        ValueBasis? basis = null;
        text = query["valueBasis"].ToString();
        if (text.Length > 0)
        {
            switch (text)
            {
                case "valuation": basis = ValueBasis.Valuation; break;
                case "buyingPrice": basis = ValueBasis.BuyingPrice; break;
                default: found["valueBasis"] = ["invalidValue"]; break;
            }
        }

        decimal? Number(string name, string code)
        {
            var value = query[name].ToString();
            if (value.Length == 0)
            {
                return null;
            }

            if (decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }

            found[name] = [code];
            return null;
        }

        var factor = Number("calculationFactor", "invalidValue");
        var stockFrom = Number("stockFrom", "invalidNumber");
        var stockTo = Number("stockTo", "invalidNumber");
        var countedFrom = Number("countedFrom", "invalidNumber");
        var countedTo = Number("countedTo", "invalidNumber");
        var differenceFrom = Number("differenceFrom", "invalidNumber");
        var differenceTo = Number("differenceTo", "invalidNumber");

        page = 1;
        text = query["page"].ToString();
        if (text.Length > 0 && !int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out page))
        {
            found["page"] = ["invalidNumber"];
            page = 1;
        }

        EvaluationSortKey? sort = null;
        text = query["sort"].ToString().Trim();
        if (text.Length > 0)
        {
            switch (text)
            {
                case "article": sort = EvaluationSortKey.Article; break;
                case "vendor": sort = EvaluationSortKey.Vendor; break;
                case "factor": sort = EvaluationSortKey.Factor; break;
                case "value": sort = EvaluationSortKey.Value; break;
                case "stock": sort = EvaluationSortKey.Stock; break;
                case "counted": sort = EvaluationSortKey.Counted; break;
                case "difference": sort = EvaluationSortKey.Difference; break;
                default: found["sort"] = ["invalidValue"]; break;
            }
        }

        if (!SortDirections.TryParse(query["dir"].ToString(), out var direction))
        {
            found["dir"] = ["invalidValue"];
        }

        var article = query["article"].ToString();
        criteria = new EvaluationCriteria(view, article.Length > 0 ? article : null, vendorId, factor, basis, stockFrom, stockTo, countedFrom, countedTo, differenceFrom, differenceTo, sort, direction);

        foreach (var (field, code) in InventoryEvaluation.Validate(criteria, page))
        {
            found.TryAdd(field, [code]);
        }

        return found.Count == 0;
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

        var outcome = await db.InTransactionAsync(async transaction =>
        {

            // The location row lock serialises creates and changes for one location, so the checks below hold until commit.
            var location = await db.LockAsync<StockLocation>(requested.LocationId, cancellationToken);
            if (location is null)
            {
                return new Outcome(LocationConflict("notFound"), "notFound");
            }

            if (!location.IsActive)
            {
                return new Outcome(LocationConflict("inactive"), "inactive");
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
                return new Outcome(await RunExistsRefusal(db, requested.LocationId, null, cancellationToken) ?? Refusal("runExists"), "runExists");
            }

            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: run.Id);
        }, cancellationToken);

        if (outcome.Refusal is { } refusal)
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

        var outcome = await db.InTransactionAsync(async transaction =>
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
                return new Outcome(LocationConflict("notFound"), "notFound");
            }

            if (!location.IsActive)
            {
                return new Outcome(LocationConflict("inactive"), "inactive");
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
                return new Outcome(Preconditions.PreconditionFailed());
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return new Outcome(await RunExistsRefusal(db, requested.LocationId, id, cancellationToken) ?? Refusal("runExists"), "runExists");
            }

            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, RunId: id);
        }, cancellationToken);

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

        var outcome = await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(context.Request, run.RowVersion) is { } stale)
            {
                return new Outcome(stale);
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

        if (outcome.Refusal is { } refused)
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

        var outcome = await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(context.Request, run.RowVersion) is { } stale)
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

        var outcome = await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new Outcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(context.Request, run.RowVersion) is { } stale)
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
            ? new Outcome(refused.ToResult(), refused.Kind == RefusalKind.Conflict ? refused.Code : null)
            : new Outcome(null, RunId: id);
        return await FinishWrite(context, db, logger, id, outcome, HistoryEvent.Booked, time, shop, cancellationToken);
    }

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
    private static async Task<IResult?> WithCurrentRun(HttpContext context, KilianDbContext db, Guid id, IResult? refusal, TimeProvider time, ShopClock shop, CancellationToken cancellationToken)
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

    private static async Task<int> CountEntriesAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.InventoryEntries.CountAsync(e => e.RunId == id, cancellationToken);

    /// <summary>409 <c>runExists</c> with the unbooked run of the location (other than <paramref name="exceptRunId"/>); <c>null</c> when none.</summary>
    private static async Task<IResult?> RunExistsRefusal(KilianDbContext db, Guid locationId, Guid? exceptRunId, CancellationToken cancellationToken)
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
    private static async Task<IResult?> DateNotAfterBookedRefusal(KilianDbContext db, Guid locationId, DateOnly inventoryDate, CancellationToken cancellationToken)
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
    private static IResult LocationConflict(string code) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["locationId"] = [code] }, statusCode: StatusCodes.Status409Conflict);

    private static bool CanManage(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.InventoryManage);
}
