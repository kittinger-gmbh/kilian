using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Vendors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Articles;

/// <summary>
/// Article endpoints (data-model.md, contracts/openapi.yaml, research R3 and R8). A write reads the vendor and the category it
/// references with update locks (see <see cref="RowLocks"/>) in the same transaction as the article, so a concurrent deactivation,
/// deletion or new subcategory is serialised with it. Lock order: vendor, then category.
/// </summary>
public static class ArticleEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Articles";

    public static IEndpointRouteBuilder MapArticles(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/articles");

        group.MapPost("/", CreateArticle)
            .WithName("createArticle")
            .WithSummary("Add an article (active)")
            .Produces<ArticleDetails>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ArticleInput)))
            .RequireAuthorization(Permissions.ArticlesEdit);

        group.MapGet("/{id:guid}", GetArticle)
            .WithName("getArticle")
            .WithSummary("One article with its EANs and created/last changed")
            .Produces<ArticleDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.ArticlesView);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.Article, id, db, cancellationToken))
            .WithName("getArticleHistory")
            .WithSummary("All history entries of an article, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.ArticlesView);

        return endpoints;
    }

    private sealed record CreateOutcome(Article? Article, Dictionary<string, string[]>? Conflicts, IResult? Refusal = null);

    private static async Task<IResult> GetArticle(Guid id, HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var article = await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent)
            .Include(a => a.Eans)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (article is null)
        {
            return Preconditions.NotFound();
        }

        // Articles are maintained by Users and Admins alike, so both see who changed them (spec assumption).
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Article, id, showActor: true, cancellationToken);
        var body = ArticleDetails.From(ArticleResponse.From(article), article.Eans.Select(ArticleEanResponse.From), created, lastChanged);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> CreateArticle(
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

        var input = ArticleInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var vendorId = input.VendorId!.Value;
        var categoryId = input.CategoryId!.Value;
        var eans = input.NormalisedEans();
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: vendor, then category. Neither can be deleted, deactivated or given subcategories before this transaction ends.
            var vendor = await db.LockAsync<Vendor>(vendorId, cancellationToken);
            var category = await db.LockAsync<Category>(categoryId, cancellationToken);

            var conflicts = new Dictionary<string, string[]>();
            if (vendor is null)
            {
                conflicts["vendorId"] = ["notFound"];
            }
            else if (!vendor.IsActive)
            {
                conflicts["vendorId"] = ["inactive"];
            }

            if (category is null)
            {
                conflicts["categoryId"] = ["notFound"];
            }
            else if (!category.IsActive)
            {
                conflicts["categoryId"] = ["inactive"];
            }
            else if (await db.Categories.AsNoTracking().AnyAsync(c => c.ParentId == categoryId, cancellationToken))
            {
                conflicts["categoryId"] = ["notLeaf"];
            }

            if (conflicts.Count > 0)
            {
                return new CreateOutcome(null, conflicts);
            }

            await db.Entry(category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
            var article = new Article
            {
                Name = input.TrimmedName!,
                VendorId = vendorId,
                Vendor = vendor,
                CategoryId = categoryId,
                Category = category,
                BuyingPrice = input.BuyingPrice!.Value,
                SellingPrice = input.SellingPrice!.Value,
            };

            // The EAN of another article is refused before anything is written; a concurrent create that wins the race is caught below.
            if (await FindOwnerAsync(db, eans, cancellationToken) is { } owner)
            {
                return new CreateOutcome(null, null, EanAssigned(logger, owner));
            }

            foreach (var ean in eans)
            {
                article.Eans.Add(new ArticleEan { Ean = ean });
            }

            if (input.GenerateCustomEan)
            {
                if (await CustomEans.NextAsync(db, cancellationToken) is not { } custom)
                {
                    logger.LogInformation("Article {Event} refused, {Code}", HistoryEvent.Created, "customRangeExhausted");
                    return new CreateOutcome(null, null, Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        extensions: new Dictionary<string, object?> { ["code"] = "customRangeExhausted" }));
                }

                article.Eans.Add(new ArticleEan { Ean = custom });
            }

            db.Articles.Add(article);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, article.Id, HistoryEvent.Created, ArticleHistory.Created(article)));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another request committed one of the EANs between the check and the insert.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                if (await FindOwnerAsync(db, eans, cancellationToken) is not { } winner)
                {
                    throw;
                }

                return new CreateOutcome(null, null, EanAssigned(logger, winner));
            }

            return new CreateOutcome(article, null);
        });

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal;
        }

        if (outcome.Article is not { } created)
        {
            var conflicts = outcome.Conflicts!;
            logger.LogInformation("Article {Event} refused, {Code}", HistoryEvent.Created, string.Join(",", conflicts.Select(e => $"{e.Key}:{e.Value[0]}")));
            return Results.ValidationProblem(conflicts, statusCode: StatusCodes.Status409Conflict);
        }

        logger.LogInformation("Article {Id} {Event}", created.Id, HistoryEvent.Created);

        var (createdStamp, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Article, created.Id, showActor: true, cancellationToken);
        var body = ArticleDetails.From(ArticleResponse.From(created), created.Eans.Select(ArticleEanResponse.From), createdStamp, lastChanged);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/articles/{created.Id}", body);
    }

    private sealed record EanOwner(string Ean, Guid Id, int ArticleNumber, string Name);

    /// <summary>The first of <paramref name="eans"/> (in list order) that an article already carries, with that article.</summary>
    private static async Task<EanOwner?> FindOwnerAsync(KilianDbContext db, IReadOnlyList<string> eans, CancellationToken cancellationToken)
    {
        if (eans.Count == 0)
        {
            return null;
        }

        var owners = await db.ArticleEans.AsNoTracking()
            .Where(e => eans.Contains(e.Ean))
            .Select(e => new EanOwner(e.Ean, e.Article!.Id, e.Article.ArticleNumber, e.Article.Name))
            .ToListAsync(cancellationToken);
        return eans.Select(ean => owners.FirstOrDefault(o => o.Ean == ean)).FirstOrDefault(o => o is not null);
    }

    private static IResult EanAssigned(ILogger logger, EanOwner owner)
    {
        logger.LogInformation("Article {Event} refused, {Code}", HistoryEvent.Created, "eanAssigned");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "eanAssigned",
                ["ean"] = owner.Ean,
                ["article"] = new Dictionary<string, object?> { ["id"] = owner.Id, ["articleNumber"] = owner.ArticleNumber, ["name"] = owner.Name },
            });
    }

    private static HistoryEntry NewEntry(
        HttpContext context,
        ILoggerFactory loggers,
        TimeProvider time,
        Guid id,
        HistoryEvent historyEvent,
        IReadOnlyList<HistoryChange> changes)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        return new HistoryEntry
        {
            EntityType = HistoryEntityType.Article,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
    }
}
