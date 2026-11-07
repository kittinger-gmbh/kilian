using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

namespace Kilian.Api.Inventory;

/// <summary>
/// Inventory entry endpoints (<c>/api/inventory-runs/{id}/scans</c> and <c>/entries</c>, contracts/openapi.yaml, research R5): the auto mode
/// scan and the paged list. A scan is one request: the EAN is normalised and checked (<see cref="Ean"/>), looked up with one seek on
/// <c>ArticleEans</c>, and inserted with quantity 1 at the article's default valuation. The client sends the entry id, so a repeated scan
/// answers 200 with the stored entry and never a second row. The run row lock (<see cref="RowLocks"/>) serialises a scan with the close,
/// the reopen and the booking of its run. Refusals are 422 (nothing saved) or 409 with a <c>code</c>; field errors are 400.
/// </summary>
public static class InventoryEntryEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Inventory";
    private const string RefusalHeader = "X-Kilian-Refusal";
    private const int LookupEanMaxLength = 200;

    public static IEndpointRouteBuilder MapInventoryEntries(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/inventory-runs");

        group.MapPost("/{id:guid}/scans", ScanEntry)
            .WithName("scanInventoryEntry")
            .WithSummary("Auto mode: add one piece by EAN")
            .Produces<InventoryEntrySavedResponse>(StatusCodes.Status200OK)
            .Produces<InventoryEntrySavedResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes))
            .RequireAuthorization(Permissions.InventoryCount);

        group.MapGet("/{id:guid}/lookup", LookupArticle)
            .WithName("lookupInventoryArticle")
            .WithSummary("Manual mode: the article for the count dialog")
            .Produces<InventoryArticleResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithMetadata(new QueryDocumentation([
                new QueryParameter("ean", JsonSchemaType.String, "The EAN as typed or scanned; exactly one of `ean` and `articleId`."),
                new QueryParameter("articleId", JsonSchemaType.String, "The article id (after the advanced search); exactly one of `ean` and `articleId`."),
            ]))
            .RequireAuthorization(Permissions.InventoryCount);

        group.MapPost("/{id:guid}/entries", CreateEntry)
            .WithName("createInventoryEntry")
            .WithSummary("Manual mode: save an entry from the count dialog")
            .Produces<InventoryEntrySavedResponse>(StatusCodes.Status200OK)
            .Produces<InventoryEntrySavedResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<InventoryArticleResponse>(StatusCodes.Status412PreconditionFailed)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes))
            .RequireAuthorization(Permissions.InventoryCount);

        group.MapGet("/{id:guid}/entries", ListEntries)
            .WithName("listInventoryEntries")
            .WithSummary("Entries, newest first, 25 per page")
            .Produces<InventoryEntryPageResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(new QueryDocumentation([new QueryParameter("page", JsonSchemaType.Integer, "Page number from 1 (25 rows per page); beyond the last page the last page is returned.")]))
            .RequireAuthorization(Permissions.InventoryView);

        return endpoints;
    }

    /// <summary>What a scan's transaction produced: a refusal, or the entry it stored (or found again) and the log outcome.</summary>
    private sealed record ScanOutcome(IResult? Refusal, string Logged, bool Created = false);

    /// <summary>What a manual entry's transaction produced: a refusal, the stale-article case, or the entry it stored (or found again).</summary>
    private sealed record EntryOutcome(IResult? Refusal, string Logged, bool Created = false, int Revalued = 0, bool ArticleChanged = false);

    // ------------------------------------------------------------------ scan

    private static async Task<IResult> ScanEntry(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var manage = CanManage(context, loggers);

        // A run that is missing, or closed or booked for a User, is missing (404) before the body is read (research R4).
        if (await VisibleRunStatus(db, id, manage, cancellationToken) is null)
        {
            return Preconditions.NotFound();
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

        if (!InventoryScanInput.TryRead(root, out var input, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var scan = input!;
        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // The run row lock first: the status checked below holds until commit, against a concurrent close, reopen or booking.
            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new ScanOutcome(Preconditions.NotFound(), "notFound");
            }

            // A repeated id answers with the stored entry, even when the run has been closed since (the retry of a lost response).
            var stored = await db.InventoryEntries.AsNoTracking()
                .Where(e => e.Id == scan.EntryId)
                .Select(e => (Guid?)e.RunId)
                .FirstOrDefaultAsync(cancellationToken);
            if (stored is { } storedRunId)
            {
                return storedRunId == id
                    ? new ScanOutcome(null, "repeated")
                    : new ScanOutcome(InvalidEntryId(), "invalidEntryId");
            }

            if (run.Status != InventoryStatus.Open)
            {
                return new ScanOutcome(Refusal("notOpen"), "notOpen");
            }

            var checkedEan = Ean.Normalise(scan.Ean);
            if (checkedEan.Ean is not { } normalised)
            {
                return new ScanOutcome(Refusal("invalidEan", new Dictionary<string, object?> { ["input"] = scan.Ean }), "invalidEan");
            }

            var article = await db.Articles.AsNoTracking()
                .Include(a => a.Vendor)
                .Where(a => a.Eans.Any(e => e.Ean == normalised))
                .FirstOrDefaultAsync(cancellationToken);
            if (article is null)
            {
                return new ScanOutcome(Refusal("noArticle", new Dictionary<string, object?> { ["ean"] = normalised }), "noArticle");
            }

            var (value, _) = Valuation.DefaultFor(article);
            var entry = new InventoryEntry
            {
                Id = scan.EntryId,
                RunId = id,
                ArticleId = article.Id,
                Quantity = 1m,
                Valuation = value,
                IsValuationAdjusted = false,
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };
            db.InventoryEntries.Add(entry);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // The id was stored by a parallel request in another run between the check and the insert: the same rules apply.
                db.ChangeTracker.Clear();
                var winner = await db.InventoryEntries.AsNoTracking()
                    .Where(e => e.Id == scan.EntryId)
                    .Select(e => e.RunId)
                    .FirstOrDefaultAsync(cancellationToken);
                return winner == id
                    ? new ScanOutcome(null, "repeated")
                    : new ScanOutcome(InvalidEntryId(), "invalidEntryId");
            }

            await transaction.CommitAsync(cancellationToken);
            return new ScanOutcome(null, "saved", Created: true);
        });

        InventoryLog.Scanned(logger, id, outcome.Logged);
        if (outcome.Refusal is { } refusal)
        {
            return refusal;
        }

        var saved = InventoryEntrySavedResponse.From(await ReadEntryAsync(db, scan.EntryId, manage, cancellationToken), revaluedCount: 0);
        context.Response.Headers.ETag = saved.Etag;
        return outcome.Created
            ? Results.Created($"/api/inventory-runs/{id}/entries/{scan.EntryId}", saved)
            : Results.Ok(saved);
    }

    // ------------------------------------------------------------------ lookup

    private static async Task<IResult> LookupArticle(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (await VisibleRunStatus(db, id, CanManage(context, loggers), cancellationToken) is null)
        {
            return Preconditions.NotFound();
        }

        var eanText = context.Request.Query["ean"].ToString();
        var articleText = context.Request.Query["articleId"].ToString();
        if (eanText.Length > 0 && articleText.Length > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ean"] = ["exclusive"], ["articleId"] = ["exclusive"] });
        }

        if (eanText.Length == 0 && articleText.Length == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ean"] = ["required"], ["articleId"] = ["required"] });
        }

        var articles = db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent);

        Article? article;
        if (eanText.Length > 0)
        {
            if (eanText.Length > LookupEanMaxLength)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["ean"] = ["tooLong"] });
            }

            var checkedEan = Ean.Normalise(eanText);
            if (checkedEan.Ean is not { } normalised)
            {
                return Refusal("invalidEan", new Dictionary<string, object?> { ["input"] = eanText });
            }

            article = await articles.Where(a => a.Eans.Any(e => e.Ean == normalised)).FirstOrDefaultAsync(cancellationToken);
            if (article is null)
            {
                return Refusal("noArticle", new Dictionary<string, object?> { ["ean"] = normalised });
            }
        }
        else
        {
            if (!Guid.TryParse(articleText, out var articleId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["articleId"] = ["invalidValue"] });
            }

            article = await articles.FirstOrDefaultAsync(a => a.Id == articleId, cancellationToken);
            if (article is null)
            {
                return Refusal("noArticle", new Dictionary<string, object?> { ["articleId"] = articleId });
            }
        }

        var body = InventoryArticleResponse.From(article);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    // ------------------------------------------------------------------ create (manual mode)

    private static async Task<IResult> CreateEntry(Guid id, HttpContext context, KilianDbContext db, TimeProvider time, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var manage = CanManage(context, loggers);
        if (await VisibleRunStatus(db, id, manage, cancellationToken) is null)
        {
            return Preconditions.NotFound();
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

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());

        // "Bewertung merken" changes the article, so it needs articles.edit on top of inventory.count. (Every role with inventory.count
        // holds articles.edit today, so this guards a future role split; it is checked here and not left to the route.)
        if (JsonBody.GetBoolean(root, "rememberValuation") == true && !actor.Permissions.Contains(Permissions.ArticlesEdit))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }

        if (!InventoryEntryCreateInput.TryRead(root, out var parsed, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var input = parsed!;
        var logger = loggers.CreateLogger(LogCategory);
        var now = time.GetUtcNow();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // The run row lock first, as in the scan: the status checked below holds until commit.
            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new EntryOutcome(Preconditions.NotFound(), "notFound");
            }

            // A repeated id answers with the stored entry, even when the run has been closed since (the retry of a lost response).
            var stored = await db.InventoryEntries.AsNoTracking()
                .Where(e => e.Id == input.Id)
                .Select(e => (Guid?)e.RunId)
                .FirstOrDefaultAsync(cancellationToken);
            if (stored is { } storedRunId)
            {
                return storedRunId == id
                    ? new EntryOutcome(null, "repeated")
                    : new EntryOutcome(InvalidEntryId(), "invalidEntryId");
            }

            if (run.Status != InventoryStatus.Open)
            {
                return new EntryOutcome(Refusal("notOpen"), "notOpen");
            }

            // With "Bewertung merken" the article row is locked until commit, so the ETag checked below holds for the write.
            var article = input.RememberValuation
                ? await db.LockAsync<Article>(input.ArticleId, cancellationToken)
                : await db.Articles.FirstOrDefaultAsync(a => a.Id == input.ArticleId, cancellationToken);
            if (article is null)
            {
                return new EntryOutcome(
                    Results.ValidationProblem(new Dictionary<string, string[]> { ["articleId"] = ["notFound"] }),
                    "articleNotFound");
            }

            await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
            var defaultValuation = Valuation.DefaultFor(article).Value;
            var revalued = 0;

            if (input.RememberValuation)
            {
                if (!ETags.TryParse(input.ArticleEtag, out var expected) || !article.RowVersion.AsSpan().SequenceEqual(expected))
                {
                    return new EntryOutcome(null, "articleChanged", ArticleChanged: true);
                }

                await db.Entry(article).Reference(a => a.Category).LoadAsync(cancellationToken);
                await db.Entry(article.Category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
                await db.Entry(article).Collection(a => a.Eans).LoadAsync(cancellationToken);

                var before = ArticleEndpoints.Copy(article);
                article.Valuation = input.Valuation;
                var changes = ArticleHistory.Changed(before, article);
                if (changes.Count > 0)
                {
                    db.HistoryEntries.Add(ArticleEndpoints.NewEntry(context, loggers, time, article.Id, HistoryEvent.Changed, changes));
                    await db.SaveChangesAsync(cancellationToken);
                }

                // The other entries first: the saved entry is never counted in revaluedCount.
                if (Valuation.DefaultChanged(before, article))
                {
                    revalued = await Valuation.RevalueOpenRunsAsync(db, article.Id, input.Valuation, cancellationToken);
                }
            }

            var entry = new InventoryEntry
            {
                Id = input.Id,
                RunId = id,
                ArticleId = article.Id,
                Quantity = input.Quantity,
                Valuation = input.Valuation,
                IsValuationAdjusted = Valuation.IsAdjusted(input.Valuation, defaultValuation, input.RememberValuation),
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };
            db.InventoryEntries.Add(entry);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // The id was stored by a parallel request between the check and the insert; the transaction (and with it any article
                // change of this request) is rolled back when it is disposed.
                db.ChangeTracker.Clear();
                var winner = await db.InventoryEntries.AsNoTracking()
                    .Where(e => e.Id == input.Id)
                    .Select(e => e.RunId)
                    .FirstOrDefaultAsync(cancellationToken);
                return winner == id
                    ? new EntryOutcome(null, "repeated")
                    : new EntryOutcome(InvalidEntryId(), "invalidEntryId");
            }

            await transaction.CommitAsync(cancellationToken);
            return new EntryOutcome(null, "saved", Created: true, Revalued: revalued);
        });

        InventoryLog.Entered(logger, id, outcome.Logged);
        db.ChangeTracker.Clear();
        if (outcome.ArticleChanged)
        {
            // 412: the article changed since the lookup; the body is the current article, the client shows it and asks again.
            var current = await db.Articles.AsNoTracking()
                .Include(a => a.Vendor)
                .Include(a => a.Category!).ThenInclude(c => c.Parent)
                .FirstOrDefaultAsync(a => a.Id == input.ArticleId, cancellationToken);
            if (current is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["articleId"] = ["notFound"] });
            }

            var body = InventoryArticleResponse.From(current);
            context.Response.Headers.ETag = body.Etag;
            context.Response.Headers[RefusalHeader] = "articleChanged";
            return Results.Json(body, statusCode: StatusCodes.Status412PreconditionFailed);
        }

        if (outcome.Refusal is { } refusal)
        {
            return refusal;
        }

        var saved = InventoryEntrySavedResponse.From(await ReadEntryAsync(db, input.Id, manage, cancellationToken), outcome.Revalued);
        context.Response.Headers.ETag = saved.Etag;
        return outcome.Created
            ? Results.Created($"/api/inventory-runs/{id}/entries/{input.Id}", saved)
            : Results.Ok(saved);
    }

    // ------------------------------------------------------------------ list

    private static async Task<IResult> ListEntries(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var manage = CanManage(context, loggers);
        if (await VisibleRunStatus(db, id, manage, cancellationToken) is null)
        {
            return Preconditions.NotFound();
        }

        var query = context.Request.Query["page"].ToString();
        var number = 1;
        if (query.Length > 0 && !int.TryParse(query, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["page"] = ["invalidNumber"] });
        }

        if (number < 1)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["page"] = ["outOfRange"] });
        }

        var matchCount = await db.InventoryEntries.AsNoTracking().CountAsync(e => e.RunId == id, cancellationToken);
        var pageCount = InventoryEntryPageResponse.PageCountOf(matchCount);
        var page = Math.Min(number, pageCount);

        var entries = await db.InventoryEntries.AsNoTracking()
            .Where(e => e.RunId == id)
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * InventoryEntryPageResponse.Size)
            .Take(InventoryEntryPageResponse.Size)
            .ToListAsync(cancellationToken);

        var articles = await ArticlesOf(db, entries.Select(e => e.ArticleId).Distinct().ToList(), cancellationToken);
        var items = entries
            .Select(e => InventoryEntryResponse.From(e, articles[e.ArticleId], manage))
            .ToList();

        return Results.Ok(new InventoryEntryPageResponse(items, page, InventoryEntryPageResponse.Size, pageCount, matchCount));
    }

    // ------------------------------------------------------------------ shared pieces

    /// <summary>The status of a run the caller may see: <c>null</c> when the run is missing, or closed or booked for a caller without <c>inventory.manage</c>.</summary>
    private static async Task<InventoryStatus?> VisibleRunStatus(KilianDbContext db, Guid id, bool manage, CancellationToken cancellationToken)
    {
        var status = await db.InventoryRuns.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => (InventoryStatus?)r.Status)
            .FirstOrDefaultAsync(cancellationToken);
        return status is null || (!manage && status != InventoryStatus.Open) ? null : status;
    }

    /// <summary>One entry with its article and vendor, as stored now.</summary>
    private static async Task<InventoryEntryResponse> ReadEntryAsync(KilianDbContext db, Guid entryId, bool showActor, CancellationToken cancellationToken)
    {
        var entry = await db.InventoryEntries.AsNoTracking().FirstAsync(e => e.Id == entryId, cancellationToken);
        var articles = await ArticlesOf(db, [entry.ArticleId], cancellationToken);
        return InventoryEntryResponse.From(entry, articles[entry.ArticleId], showActor);
    }

    /// <summary>The articles with their vendors by id, in one query.</summary>
    private static async Task<Dictionary<Guid, Article>> ArticlesOf(KilianDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Where(a => ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);

    /// <summary>400 <c>invalidEntryId</c>: the id belongs to an entry of another run.</summary>
    private static IResult InvalidEntryId() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["entryId"] = ["invalidEntryId"] });

    /// <summary>A 409 or 422 refusal with a <c>code</c> and optional members (the <c>InventoryRefusal</c> schema).</summary>
    private static IResult Refusal(string code, IReadOnlyDictionary<string, object?>? members = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in members ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        // The state refusal (notOpen) is a 409; the EAN refusals (noArticle, invalidEan) are 422: nothing was saved in either case.
        var status = code is "noArticle" or "invalidEan" ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status409Conflict;
        return Results.Problem(statusCode: status, extensions: extensions);
    }

    private static bool CanManage(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.InventoryManage);
}
