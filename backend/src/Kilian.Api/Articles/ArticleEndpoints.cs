using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Inventory;
using Kilian.Api.Stock;
using Kilian.Api.Vendors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.OpenApi;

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

        group.MapGet("/", ListArticles)
            .WithName("listArticles")
            .WithSummary("One page (50) of matching articles, with match and total counts")
            .Produces<ArticlePage>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithMetadata(new QueryDocumentation(ListParameters))
            .RequireAuthorization(Permissions.ArticlesView);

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

        group.MapGet("/lookup", LookupArticle)
            .WithTags("ArticleLookup")
            .WithName("lookupArticle")
            .WithSummary("Scanner and search lookup for the movement editors: an EAN match or up to 50 text matches")
            .Produces<ArticleLookupResult>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithMetadata(new QueryDocumentation(LookupParameters))
            .RequireAuthorization(Permissions.StockMovementsView);

        group.MapGet("/{id:guid}", GetArticle)
            .WithName("getArticle")
            .WithSummary("One article with its EANs and created/last changed")
            .Produces<ArticleDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.ArticlesView);

        group.MapPut("/{id:guid}", UpdateArticle)
            .WithName("updateArticle")
            .WithSummary("Replace name, vendor, category, prices and EAN list of an article")
            .Produces<ArticleDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ArticleInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.ArticlesEdit);

        group.MapPut("/{id:guid}/active", SetArticleActive)
            .WithName("setArticleActive")
            .WithSummary("Deactivate or reactivate an article")
            .Produces<ArticleDetails>()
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
            .RequireAuthorization(Permissions.ArticlesEdit);

        group.MapGet("/{id:guid}/stock-movements", ArticleMovements.List)
            .WithName("listArticleStockMovements")
            .WithSummary("Finalized movements that changed the stock of the article")
            .Produces<ArticleMovementPage>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(new QueryDocumentation([new QueryParameter("page", JsonSchemaType.Integer, "Page number from 1 (50 rows per page); beyond the last page the list is empty.")]))
            .RequireAuthorization(Permissions.StockMovementsView);

        group.MapDelete("/{id:guid}", DeleteArticle)
            .WithName("deleteArticle")
            .WithSummary("Permanently delete an article with its EANs; refused while finalized stock movements refer to it")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.ArticlesDelete);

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

    /// <summary>The query parameters of <c>listArticles</c> (contracts/openapi.yaml), documented through <see cref="QueryDocumentation"/>.</summary>
    private static readonly IReadOnlyList<QueryParameter> ListParameters =
    [
        new("q", JsonSchemaType.String, "Name contains `q`, or an EAN contains the digits of `q` (spaces and hyphens removed). 13 digits → exact EAN match."),
        new("name", JsonSchemaType.String, "Every whitespace-separated word (at most 10) is contained in the name, ignoring capitalisation."),
        new("manufacturerNumber", JsonSchemaType.String, "The manufacturer number (Herstellerartikelnummer) contains `manufacturerNumber`, ignoring capitalisation."),
        new("vendorId", JsonSchemaType.String, "Vendor (GUID)."),
        new("categoryId", JsonSchemaType.String, "Category (GUID); a parent category includes its subcategories."),
        new("sellingPriceFrom", JsonSchemaType.Number, "Inclusive lower bound of the selling price."),
        new("sellingPriceTo", JsonSchemaType.Number, "Inclusive upper bound of the selling price."),
        new("buyingPriceFrom", JsonSchemaType.Number, "Inclusive lower bound of the buying price."),
        new("buyingPriceTo", JsonSchemaType.Number, "Inclusive upper bound of the buying price."),
        new("ean", JsonSchemaType.String, "Contained in an EAN; each `?` is exactly one unknown digit. 1 to 13 digits or `?`."),
        new("status", JsonSchemaType.String, "`active` (default), `inactive` or `all`."),
        new("stock", JsonSchemaType.String, "`all` (default), `inStock` (total stock above 0), `noStock` (total stock 0) or `negative` (total stock below 0)."),
        new("stockLocationId", JsonSchemaType.String, "Location (GUID): only articles with stock above 0 there; adds `stockAtLocation` to every item."),
        new("sort", JsonSchemaType.String, "Column to order the whole result by: `name` (default), `vendor`, `category`, `sellingPrice` or `stock`. Ties fall back to name, then id."),
        new("dir", JsonSchemaType.String, "Direction of `sort`: `asc` (default) or `desc`; ignored without `sort`."),
        new("page", JsonSchemaType.Integer, "1-based page; beyond the last page the last page is returned."),
    ];

    /// <summary>The query parameters of <c>lookupArticle</c> (contracts/openapi.yaml), documented through <see cref="QueryDocumentation"/>.</summary>
    private static readonly IReadOnlyList<QueryParameter> LookupParameters =
    [
        new("input", JsonSchemaType.String, "Required, at most 200 characters. A valid EAN (8, 12 or 13 digits, spaces and hyphens ignored) is matched exactly; anything else by name (contains) or manufacturer number (contains, an exact match first)."),
        new("vendorId", JsonSchemaType.String, "Vendor (GUID): restricts the matches to its articles; an EAN of another vendor's article is reported as `otherVendor`."),
        new("locationId", JsonSchemaType.String, "Location (GUID): adds `stockAtLocation` to every article."),
    ];

    private sealed record CreateOutcome(Article? Article, Dictionary<string, string[]>? Conflicts, IResult? Refusal = null);

    private static async Task<IResult> ListArticles(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var query = ArticleQuery.Parse(context.Request.Query);
        if (!query.IsValid)
        {
            return Results.ValidationProblem(query.Errors);
        }

        var matches = Filter(db, db.Articles.AsNoTracking(), query.Criteria);
        var matchCount = await matches.CountAsync(cancellationToken);
        var totalCount = await db.Articles.CountAsync(cancellationToken);
        var page = Math.Min(query.Criteria.Page, ArticlePage.PageCountOf(matchCount));

        // The page is cut from the ids alone, so the order (a stock sum, a vendor or category name) is computed without reading every
        // matching article row; then the page's articles come with vendor and category (with the parent for the display name) in one
        // query, put back in that order.
        var pageIds = await matches
            .OrderedBy(db, query.Criteria)
            .Skip((page - 1) * ArticlePage.Size)
            .Take(ArticlePage.Size)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        var byId = await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent)
            .Where(a => pageIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var articles = pageIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();

        // The stock of the page's articles: one grouped query for the totals, one more for the chosen location.
        var ids = articles.Select(a => a.Id).ToList();
        var totals = await ArticleStock.TotalsAsync(db, ids, cancellationToken);
        var atLocation = query.Criteria.StockLocationId is { } locationId
            ? await ArticleStock.AtLocationAsync(db, ids, locationId, cancellationToken)
            : null;
        var items = articles
            .Select(a => ArticleResponse.From(a, totals.GetValueOrDefault(a.Id), atLocation?.GetValueOrDefault(a.Id)))
            .ToList();

        return Results.Ok(ArticlePage.Of(items, page, matchCount, totalCount));
    }

    /// <summary>
    /// The order of the list (feature 008, research R2, R3): the chosen column, then the default order (name, id) so that equal values page stably. The
    /// column comes from a closed set and every expression is fixed; nothing of the query string reaches the SQL text.
    /// </summary>
    private static IOrderedQueryable<Article> OrderedBy(this IQueryable<Article> articles, KilianDbContext db, ArticleCriteria criteria)
    {
        var descending = criteria.Direction == SortDirection.Desc;
        IOrderedQueryable<Article> Ordered<TKey>(System.Linq.Expressions.Expression<Func<Article, TKey>> key) =>
            descending ? articles.OrderByDescending(key) : articles.OrderBy(key);
        IOrderedQueryable<Article> Then<TKey>(IOrderedQueryable<Article> ordered, System.Linq.Expressions.Expression<Func<Article, TKey>> key) =>
            descending ? ordered.ThenByDescending(key) : ordered.ThenBy(key);

        IOrderedQueryable<Article> chosen;
        switch (criteria.Sort)
        {
            case ArticleSortKey.Vendor:
                chosen = Ordered(a => a.Vendor!.Name);
                break;
            case ArticleSortKey.Category:
                // The display name is "Parent | Child": the parent (or the category itself) first, then the child.
                chosen = Then(Ordered(a => a.Category!.Parent != null ? a.Category.Parent.Name : a.Category.Name), a => a.Category!.Parent != null ? a.Category.Name : "");
                break;
            case ArticleSortKey.SellingPrice:
                chosen = Ordered(a => a.SellingPrice);
                break;
            case ArticleSortKey.Stock:
                chosen = Ordered(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => (decimal?)s.Quantity) ?? 0m);
                break;
            default:
                // Name is the default order itself: only the direction applies, ties fall back to the id in the same direction.
                return criteria.Sort == ArticleSortKey.Name && descending
                    ? articles.OrderByDescending(a => a.Name).ThenBy(a => a.Id)
                    : articles.OrderBy(a => a.Name).ThenBy(a => a.Id);
        }

        return chosen.ThenBy(a => a.Name).ThenBy(a => a.Id);
    }

    /// <summary>The criteria as one AND-combined filter that translates to SQL (research R4); EAN and stock conditions are subqueries.</summary>
    private static IQueryable<Article> Filter(KilianDbContext db, IQueryable<Article> articles, ArticleCriteria criteria)
    {
        if (criteria.Search is { } search)
        {
            // Spaces and hyphens are typing aids in a scanned or copied EAN; only a pure digit string can match an EAN.
            var digits = search.Replace(" ", "").Replace("-", "");
            if (digits.Length == 13 && digits.All(char.IsAsciiDigit))
            {
                // A complete EAN is one seek on the primary key. A name holding the same 13 digits is not worth the name scan (SC-003).
                articles = articles.Where(a => a.Eans.Any(e => e.Ean == digits));
            }
            else if (digits.Length > 0 && digits.All(char.IsAsciiDigit))
            {
                articles = articles.Where(a => a.Name.Contains(search) || a.Eans.Any(e => e.Ean.Contains(digits)));
            }
            else
            {
                articles = articles.Where(a => a.Name.Contains(search));
            }
        }

        if (criteria.ManufacturerNumber is { } manufacturerNumber)
        {
            articles = articles.Where(a => a.ManufacturerNumber != null && a.ManufacturerNumber.Contains(manufacturerNumber));
        }

        foreach (var word in criteria.NameWords)
        {
            var part = word;
            articles = articles.Where(a => a.Name.Contains(part));
        }

        if (criteria.VendorId is { } vendorId)
        {
            articles = articles.Where(a => a.VendorId == vendorId);
        }

        if (criteria.CategoryId is { } categoryId)
        {
            // A parent category includes its subcategories.
            articles = articles.Where(a => a.CategoryId == categoryId || a.Category!.ParentId == categoryId);
        }

        if (criteria.SellingPriceFrom is { } from)
        {
            articles = articles.Where(a => a.SellingPrice >= from);
        }

        if (criteria.SellingPriceTo is { } to)
        {
            articles = articles.Where(a => a.SellingPrice <= to);
        }

        if (criteria.BuyingPriceFrom is { } buyingFrom)
        {
            articles = articles.Where(a => a.BuyingPrice >= buyingFrom);
        }

        if (criteria.BuyingPriceTo is { } buyingTo)
        {
            articles = articles.Where(a => a.BuyingPrice <= buyingTo);
        }

        if (criteria.Ean is { } ean)
        {
            // Validated to digits and "?" only, so the pattern carries no LIKE wildcard of its own; each "?" is one digit (LIKE "_").
            var like = "%" + ean.Replace('?', '_') + "%";
            articles = articles.Where(a => a.Eans.Any(e => EF.Functions.Like(e.Ean, like)));
        }

        // Stock is the ledger sum (research R5), read from the indexed view ArticleLocationStock: the total for the stock criterion, the sum
        // at the location for stockLocationId.
        articles = criteria.Stock switch
        {
            ArticleStockFilter.InStock => articles.Where(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => s.Quantity) > 0),
            ArticleStockFilter.NoStock => articles.Where(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => s.Quantity) == 0),
            ArticleStockFilter.Negative => articles.Where(a => db.ArticleLocationStocks.Where(s => s.ArticleId == a.Id).Sum(s => s.Quantity) < 0),
            _ => articles,
        };

        if (criteria.StockLocationId is { } location)
        {
            articles = articles.Where(a => db.ArticleLocationStocks.Any(s => s.ArticleId == a.Id && s.LocationId == location && s.Quantity > 0));
        }

        return criteria.Status switch
        {
            ArticleStatusFilter.Active => articles.Where(a => a.IsActive),
            ArticleStatusFilter.Inactive => articles.Where(a => !a.IsActive),
            _ => articles,
        };
    }

    private static async Task<IResult> LookupArticle(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var outcome = await ArticleLookup.LookupAsync(context.Request.Query, db, cancellationToken);
        return outcome.Refusal is { } refusal ? refusal.ToResult() : Results.Ok(outcome.Result);
    }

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
        var stock = await ArticleStock.DetailsAsync(db, article.Id, cancellationToken);
        var body = ArticleDetails.From(ArticleResponse.From(article, stock.Total), article.Valuation, ArticleEanResponse.InOrder(article.Eans), created, lastChanged, stock);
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
        var mainEan = input.NormalisedMainEan();
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.InTransactionAsync<CreateOutcome>(async transaction =>
        {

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
            if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, Guid.Empty, cancellationToken) is { } numberOwner)
            {
                return new CreateOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Created, input.TrimmedManufacturerNumber!, numberOwner));
            }

            var article = new Article
            {
                Name = input.TrimmedName!,
                ManufacturerNumber = input.TrimmedManufacturerNumber,
                VendorId = vendorId,
                Vendor = vendor,
                CategoryId = categoryId,
                Category = category,
                BuyingPrice = input.BuyingPrice!.Value,
                SellingPrice = input.SellingPrice!.Value,
                Valuation = input.Valuation,
            };

            if (await ReplaceEansAsync(transaction, db, article, eans, input.GenerateCustomEan, mainEan, logger, HistoryEvent.Created, cancellationToken) is { } eanRefusal)
            {
                return new CreateOutcome(null, null, eanRefusal);
            }

            db.Articles.Add(article);
            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, article.Id, HistoryEvent.Created, actor, time.GetUtcNow(), ArticleHistory.Created(article));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another request committed one of the EANs or the manufacturer number between the check and the insert.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                if (await FindOwnerAsync(db, eans, article.Id, cancellationToken) is { } winner)
                {
                    return new CreateOutcome(null, null, EanAssigned(logger, HistoryEvent.Created, winner));
                }

                if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, article.Id, cancellationToken) is { } numberWinner)
                {
                    return new CreateOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Created, input.TrimmedManufacturerNumber!, numberWinner));
                }

                throw;
            }

            return new CreateOutcome(article, null);
        }, cancellationToken);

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

        logger.LogInformation("Article {Id} {Event}, {EanCount} EANs", created.Id, HistoryEvent.Created, created.Eans.Count);

        var (createdStamp, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Article, created.Id, showActor: true, cancellationToken);
        var stock = await ArticleStock.DetailsAsync(db, created.Id, cancellationToken);
        var body = ArticleDetails.From(ArticleResponse.From(created, stock.Total), created.Valuation, ArticleEanResponse.InOrder(created.Eans), createdStamp, lastChanged, stock);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/articles/{created.Id}", body);
    }

    private sealed record EanOwner(string Ean, Guid Id, string Name);

    private sealed record NumberOwner(Guid Id, string Name);

    /// <summary>
    /// Makes the EANs of <paramref name="article"/> exactly <paramref name="eans"/> (in list order) plus, when asked, a new custom EAN: stored EANs
    /// that are not listed are removed, listed ones that are new are added. Returns the refusal (<c>eanAssigned</c>, <c>customRangeExhausted</c>), or
    /// <c>null</c>. The EAN of another article is refused before anything is written; a concurrent write that wins the race is caught at the save.
    /// </summary>
    private static async Task<IResult?> ReplaceEansAsync(
        IDbContextTransaction transaction,
        KilianDbContext db,
        Article article,
        IReadOnlyList<string> eans,
        bool generateCustomEan,
        string? mainEan,
        ILogger logger,
        HistoryEvent historyEvent,
        CancellationToken cancellationToken)
    {
        if (await FindOwnerAsync(db, eans, article.Id, cancellationToken) is { } owner)
        {
            return EanAssigned(logger, historyEvent, owner);
        }

        string? custom = null;
        if (generateCustomEan)
        {
            if (await CustomEans.NextAsync(db, cancellationToken) is not { } next)
            {
                logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "customRangeExhausted");
                await transaction.RollbackAsync(cancellationToken);
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = "customRangeExhausted" });
            }

            custom = next;
        }

        var wanted = eans.ToHashSet(StringComparer.Ordinal);
        var kept = article.Eans.Where(e => wanted.Contains(e.Ean)).ToList();
        var keptSet = kept.Select(e => e.Ean).ToHashSet(StringComparer.Ordinal);
        var added = eans.Where(e => !keptSet.Contains(e)).ToList();
        if (custom is not null)
        {
            added.Add(custom);
        }

        var currentMain = article.Eans.FirstOrDefault(e => e.IsMain);
        var main = MainEan.Resolve(currentMain?.Ean, kept.Select(e => new StoredEan(e.Ean, e.AddedOrder)).ToList(), added, mainEan);
        if (main.Error is { } mainError)
        {
            logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "mainEan:" + mainError);
            await transaction.RollbackAsync(cancellationToken);
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["mainEan"] = [mainError] });
        }

        foreach (var removed in article.Eans.Where(e => !wanted.Contains(e.Ean)).ToList())
        {
            article.Eans.Remove(removed);
            db.ArticleEans.Remove(removed);
        }

        if (currentMain is not null && currentMain.Ean != main.MainEan)
        {
            // Clear the old flag in the database first, so the filtered unique index never sees two main EANs whatever order EF writes the rows in.
            await db.ArticleEans.Where(e => e.ArticleId == article.Id && e.IsMain).ExecuteUpdateAsync(s => s.SetProperty(e => e.IsMain, false), cancellationToken);
            if (db.Entry(currentMain).State != EntityState.Deleted)
            {
                currentMain.IsMain = false;
                db.Entry(currentMain).Property(e => e.IsMain).OriginalValue = false;
            }
        }

        foreach (var ean in added)
        {
            // EF inserts new rows sorted by key, not in list order; the order values are taken from the sequence here, in list order.
            var order = await NextAddedOrderAsync(db, cancellationToken);
            article.Eans.Add(new ArticleEan { Ean = ean, IsMain = ean == main.MainEan, AddedOrder = order });
        }

        foreach (var existing in kept.Where(e => e.Ean == main.MainEan && !e.IsMain))
        {
            existing.IsMain = true;
        }

        return null;
    }

    /// <summary>The next value of the sequence <c>ArticleEanOrder</c>, read on the context's connection and transaction (a sequence call cannot be composed into an EF query).</summary>
    private static async Task<long> NextAddedOrderAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT NEXT VALUE FOR ArticleEanOrder";
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }

    /// <summary>The first of <paramref name="eans"/> (in list order) that an article other than <paramref name="ownId"/> already carries, with that article.</summary>
    private static async Task<EanOwner?> FindOwnerAsync(KilianDbContext db, IReadOnlyList<string> eans, Guid ownId, CancellationToken cancellationToken)
    {
        if (eans.Count == 0)
        {
            return null;
        }

        var owners = await db.ArticleEans.AsNoTracking()
            .Where(e => eans.Contains(e.Ean) && e.ArticleId != ownId)
            .Select(e => new EanOwner(e.Ean, e.Article!.Id, e.Article.Name))
            .ToListAsync(cancellationToken);
        return eans.Select(ean => owners.FirstOrDefault(o => o.Ean == ean)).FirstOrDefault(o => o is not null);
    }

    /// <summary>
    /// The refusal of a delete while the article is referred to: finalized movements (<c>hasStockMovements</c>) first, then count entries
    /// of inventory runs (<c>hasInventoryEntries</c>). <c>null</c> when nothing refers to it.
    /// </summary>
    private static async Task<IResult?> ReferenceRefusal(KilianDbContext db, ILogger logger, Guid id, CancellationToken cancellationToken)
    {
        var movements = await MovementReferences.CountForArticle(db, id, cancellationToken);
        if (movements > 0)
        {
            return HasStockMovements(logger, id, movements);
        }

        var entries = await db.InventoryEntries.AsNoTracking().CountAsync(e => e.ArticleId == id, cancellationToken);
        return entries > 0 ? HasInventoryEntries(logger, id, entries) : null;
    }

    /// <summary>409 <c>hasStockMovements</c> with the number of finalized movements that refer to the article (contract <c>ArticleRefusal</c>).</summary>
    private static IResult HasStockMovements(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Article {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasStockMovements");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasStockMovements", ["count"] = count });
    }

    /// <summary>409 <c>hasInventoryEntries</c> with the number of count entries of inventory runs that refer to the article (contract <c>ArticleRefusal</c>).</summary>
    private static IResult HasInventoryEntries(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Article {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasInventoryEntries");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasInventoryEntries", ["count"] = count });
    }

    /// <summary>409 <c>hasStock</c> with the article's total stock (contract <c>ArticleRefusal</c>): deactivation refused.</summary>
    private static IResult HasStock(ILogger logger, Guid id, decimal stockTotal)
    {
        logger.LogInformation("Article {Id} {Event} refused, {Code}", id, HistoryEvent.Deactivated, "hasStock");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasStock", ["stockTotal"] = stockTotal });
    }

    private static IResult EanAssigned(ILogger logger, HistoryEvent historyEvent, EanOwner owner)
    {
        logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "eanAssigned");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "eanAssigned",
                ["ean"] = owner.Ean,
                ["article"] = new Dictionary<string, object?> { ["id"] = owner.Id, ["name"] = owner.Name },
            });
    }

    /// <summary>The article of <paramref name="vendorId"/> other than <paramref name="ownId"/> that holds <paramref name="number"/> (the database collation ignores capitalisation).</summary>
    private static async Task<NumberOwner?> FindNumberOwnerAsync(KilianDbContext db, Guid vendorId, string? number, Guid ownId, CancellationToken cancellationToken)
    {
        if (number is null)
        {
            return null;
        }

        return await db.Articles.AsNoTracking()
            .Where(a => a.VendorId == vendorId && a.ManufacturerNumber == number && a.Id != ownId)
            .Select(a => new NumberOwner(a.Id, a.Name))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static IResult ManufacturerNumberAssigned(ILogger logger, HistoryEvent historyEvent, string number, NumberOwner owner)
    {
        logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "manufacturerNumberAssigned");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "manufacturerNumberAssigned",
                ["manufacturerNumber"] = number,
                ["article"] = new Dictionary<string, object?> { ["id"] = owner.Id, ["name"] = owner.Name },
            });
    }

    private static async Task<IResult> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Articles.AsNoTracking().AnyAsync(a => a.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();

    /// <summary>A detached copy for the history diff; the tracked entity is changed afterwards. Vendor, category (with parent) and EANs must be loaded.</summary>
    internal static Article Copy(Article article) => new()
    {
        Id = article.Id,
        Name = article.Name,
        ManufacturerNumber = article.ManufacturerNumber,
        VendorId = article.VendorId,
        Vendor = article.Vendor,
        CategoryId = article.CategoryId,
        Category = article.Category,
        BuyingPrice = article.BuyingPrice,
        SellingPrice = article.SellingPrice,
        Valuation = article.Valuation,
        IsActive = article.IsActive,
        RowVersion = article.RowVersion,
        Eans = article.Eans.Select(e => new ArticleEan { Ean = e.Ean, ArticleId = e.ArticleId, IsMain = e.IsMain, AddedOrder = e.AddedOrder }).ToList(),
    };

    /// <summary>Locks the article, rechecks the precondition against the locked row and loads vendor, category (with parent) and EANs; <c>null</c> article with a refusal otherwise.</summary>
    private static async Task<(Article? Article, IResult? Refusal)> LockArticleAsync(
        KilianDbContext db,
        HttpRequest request,
        Guid id,
        bool loadVendor,
        bool loadCategory,
        CancellationToken cancellationToken)
    {
        var article = await db.LockAsync<Article>(id, cancellationToken);
        if (article is null)
        {
            return (null, Preconditions.NotFound());
        }

        if (Preconditions.Check(request, article.RowVersion) is { } stale)
        {
            return (null, stale);
        }

        if (loadVendor)
        {
            await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
        }

        if (loadCategory)
        {
            await db.Entry(article).Reference(a => a.Category).LoadAsync(cancellationToken);
            await db.Entry(article.Category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
        }

        await db.Entry(article).Collection(a => a.Eans).LoadAsync(cancellationToken);
        return (article, null);
    }

    private sealed record WriteOutcome(Article? Article, Dictionary<string, string[]>? Conflicts, IResult? Refusal, bool Changed);

    private static async Task<IResult> OkWithDetails(HttpContext context, KilianDbContext db, Article article, CancellationToken cancellationToken)
    {
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Article, article.Id, showActor: true, cancellationToken);
        var stock = await ArticleStock.DetailsAsync(db, article.Id, cancellationToken);
        var body = ArticleDetails.From(ArticleResponse.From(article, stock.Total), article.Valuation, ArticleEanResponse.InOrder(article.Eans), created, lastChanged, stock);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    /// <summary>The 404, 428 and 412 refusals, in this order (research R7), from a fresh read of the article; <c>null</c> when the request may go on.</summary>
    private static async Task<IResult?> CheckPreconditions(HttpContext context, KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var rowVersion = await db.Articles.AsNoTracking().Where(a => a.Id == id).Select(a => a.RowVersion).FirstOrDefaultAsync(cancellationToken);
        return Preconditions.Check(context.Request, rowVersion);
    }

    private static async Task<IResult> UpdateArticle(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R7): existence, If-Match presence, If-Match value, then the body.
        if (await CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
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

        var input = ArticleInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var vendorId = input.VendorId!.Value;
        var categoryId = input.CategoryId!.Value;
        var eans = input.NormalisedEans();
        var mainEan = input.NormalisedMainEan();
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.InTransactionAsync<WriteOutcome>(async transaction =>
        {

            // Only a vendor or category that changes is checked and locked (FR-006); lock order: vendor, category, then the article.
            var current = await db.Articles.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.VendorId, a.CategoryId }).FirstOrDefaultAsync(cancellationToken);
            if (current is null)
            {
                return new WriteOutcome(null, null, Preconditions.NotFound(), false);
            }

            var vendorChanges = vendorId != current.VendorId;
            var categoryChanges = categoryId != current.CategoryId;
            var newVendor = vendorChanges ? await db.LockAsync<Vendor>(vendorId, cancellationToken) : null;
            var newCategory = categoryChanges ? await db.LockAsync<Category>(categoryId, cancellationToken) : null;

            var (article, stale) = await LockArticleAsync(db, request, id, loadVendor: !vendorChanges, loadCategory: !categoryChanges, cancellationToken);
            if (article is null)
            {
                return new WriteOutcome(null, null, stale, false);
            }

            var conflicts = new Dictionary<string, string[]>();
            if (vendorChanges)
            {
                if (newVendor is null)
                {
                    conflicts["vendorId"] = ["notFound"];
                }
                else if (!newVendor.IsActive)
                {
                    conflicts["vendorId"] = ["inactive"];
                }
            }

            if (categoryChanges)
            {
                if (newCategory is null)
                {
                    conflicts["categoryId"] = ["notFound"];
                }
                else if (!newCategory.IsActive)
                {
                    conflicts["categoryId"] = ["inactive"];
                }
                else if (await db.Categories.AsNoTracking().AnyAsync(c => c.ParentId == categoryId, cancellationToken))
                {
                    conflicts["categoryId"] = ["notLeaf"];
                }
            }

            if (conflicts.Count > 0)
            {
                return new WriteOutcome(null, conflicts, null, false);
            }

            if (vendorChanges)
            {
                await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
            }

            if (categoryChanges)
            {
                await db.Entry(article).Reference(a => a.Category).LoadAsync(cancellationToken);
                await db.Entry(article.Category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
            }

            var before = Copy(article);
            if (vendorChanges)
            {
                article.VendorId = vendorId;
                article.Vendor = newVendor;
            }

            if (categoryChanges)
            {
                await db.Entry(newCategory!).Reference(c => c.Parent).LoadAsync(cancellationToken);
                article.CategoryId = categoryId;
                article.Category = newCategory;
            }

            if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, id, cancellationToken) is { } numberOwner)
            {
                return new WriteOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Changed, input.TrimmedManufacturerNumber!, numberOwner), false);
            }

            article.Name = input.TrimmedName!;
            article.ManufacturerNumber = input.TrimmedManufacturerNumber;
            article.BuyingPrice = input.BuyingPrice!.Value;
            article.SellingPrice = input.SellingPrice!.Value;
            article.Valuation = input.Valuation;
            if (await ReplaceEansAsync(transaction, db, article, eans, input.GenerateCustomEan, mainEan, logger, HistoryEvent.Changed, cancellationToken) is { } eanRefusal)
            {
                return new WriteOutcome(null, null, eanRefusal, false);
            }

            var changes = ArticleHistory.Changed(before, article);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag. Discard the tracked edits (a skipped custom number stays skipped).
                return new WriteOutcome(null, null, null, false);
            }

            // The entity is written even when only the EANs changed, so the rowversion (and with it the ETag) covers them.
            db.Entry(article).Property(a => a.Name).IsModified = true;
            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, id, HistoryEvent.Changed, actor, time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);

                // A changed default valuation reaches the open inventory runs in the same transaction (inventory research R6).
                if (Valuation.DefaultChanged(before, article))
                {
                    await Valuation.RevalueOpenRunsAsync(db, id, Valuation.DefaultFor(article).Value, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new WriteOutcome(null, null, gone, false);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another request committed one of the EANs or the manufacturer number between the check and the write.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                if (await FindOwnerAsync(db, eans, id, cancellationToken) is { } winner)
                {
                    return new WriteOutcome(null, null, EanAssigned(logger, HistoryEvent.Changed, winner), false);
                }

                if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, id, cancellationToken) is { } numberWinner)
                {
                    return new WriteOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Changed, input.TrimmedManufacturerNumber!, numberWinner), false);
                }

                throw;
            }

            return new WriteOutcome(article, null, null, true);
        }, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal;
        }

        if (outcome.Conflicts is { } refused)
        {
            logger.LogInformation("Article {Event} refused, {Code}", HistoryEvent.Changed, string.Join(",", refused.Select(e => $"{e.Key}:{e.Value[0]}")));
            return Results.ValidationProblem(refused, statusCode: StatusCodes.Status409Conflict);
        }

        db.ChangeTracker.Clear();
        if (outcome.Changed)
        {
            logger.LogInformation("Article {Id} {Event}, {EanCount} EANs", id, HistoryEvent.Changed, outcome.Article!.Eans.Count);
            return await OkWithDetails(context, db, outcome.Article!, cancellationToken);
        }

        return await ReadCurrent(context, db, id, cancellationToken);
    }

    /// <summary>The article as stored, for a request that changed nothing.</summary>
    private static async Task<IResult> ReadCurrent(HttpContext context, KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var article = await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent)
            .Include(a => a.Eans)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        return article is null ? Preconditions.NotFound() : await OkWithDetails(context, db, article, cancellationToken);
    }

    private static async Task<IResult> SetArticleActive(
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

        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        var logger = loggers.CreateLogger(LogCategory);
        var outcome = await db.InTransactionAsync<WriteOutcome>(async transaction =>
        {

            var (article, stale) = await LockArticleAsync(db, request, id, loadVendor: true, loadCategory: true, cancellationToken);
            if (article is null)
            {
                return new WriteOutcome(null, null, stale, false);
            }

            if (article.IsActive == isActive)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new WriteOutcome(article, null, null, false);
            }

            if (!isActive)
            {
                // The article row is locked, so a delivery finalize that touches the article waits for this transaction (or finished before it).
                var totals = await ArticleStock.TotalsAsync(db, [id], cancellationToken);
                if (totals.GetValueOrDefault(id) is var total && total != 0)
                {
                    return new WriteOutcome(null, null, HasStock(loggers.CreateLogger(LogCategory), id, MovementResponse.Plain(total)), false);
                }
            }

            var before = Copy(article);
            article.IsActive = isActive;
            var changes = isActive ? ArticleHistory.Reactivated(before, article) : ArticleHistory.Deactivated(before, article);
            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, id, isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated, actor, time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new WriteOutcome(null, null, gone, false);
            }

            return new WriteOutcome(article, null, null, true);
        }, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal;
        }

        if (outcome.Changed)
        {
            logger.LogInformation("Article {Id} {Event}", id, isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated);
        }

        return await OkWithDetails(context, db, outcome.Article!, cancellationToken);
    }

    private static async Task<IResult> DeleteArticle(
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
        var result = await db.InTransactionAsync<IResult>(async transaction =>
        {

            var (article, stale) = await LockArticleAsync(db, context.Request, id, loadVendor: true, loadCategory: true, cancellationToken);
            if (article is null)
            {
                return stale!;
            }

            // Research R9: a ledger row of the article (any finalized movement) refuses the delete, and so does a count entry of an inventory
            // run (007, spec edge case). The foreign keys are the backstop (see the catch below); the article lock above keeps a finalization
            // or a new entry of the article out until this ends.
            if (await ReferenceRefusal(db, logger, id, cancellationToken) is { } referenced)
            {
                return referenced;
            }

            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, id, HistoryEvent.Deleted, actor, time.GetUtcNow(), ArticleHistory.Deleted(article));
            db.Articles.Remove(article);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return gone;
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // A movement was finalized or an entry counted between the check and the delete: the foreign key refuses it and nothing is written.
                db.ChangeTracker.Clear();
                if (await ReferenceRefusal(db, logger, id, cancellationToken) is { } raced)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return raced;
                }

                throw;
            }

            logger.LogInformation("Article {Id} {Event}", id, HistoryEvent.Deleted);
            return Results.NoContent();
        }, cancellationToken);

        return result;
    }
}
