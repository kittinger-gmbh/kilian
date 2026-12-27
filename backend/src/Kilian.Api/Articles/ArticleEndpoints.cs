using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;
using Microsoft.AspNetCore.Mvc;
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
        new("sort", JsonSchemaType.String, "Column to order the whole result by: `name` (default), `vendor`, `category`, `sellingPrice` (articles without a price last) or `stock`. Ties fall back to name, then id."),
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

    private static async Task<IResult> ListArticles(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var query = ArticleQuery.Parse(context.Request.Query);
        if (!query.IsValid)
        {
            return Results.ValidationProblem(query.Errors);
        }

        return Results.Ok(await ArticleQueries.PageAsync(db, query.Criteria, cancellationToken));
    }

    private static async Task<IResult> LookupArticle(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var outcome = await ArticleLookup.LookupAsync(context.Request.Query, db, cancellationToken);
        return outcome.Refusal is { } refusal ? refusal.ToResult() : Results.Ok(outcome.Result);
    }

    private static async Task<IResult> GetArticle(Guid id, HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        if (await ArticleQueries.FindDetailsAsync(db, id, cancellationToken) is not { } body)
        {
            return Preconditions.NotFound();
        }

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
        var outcome = await ArticleService.CreateAsync(RequestOf(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        if (outcome.Conflicts is { } conflicts)
        {
            return Results.ValidationProblem(conflicts, statusCode: StatusCodes.Status409Conflict);
        }

        var created = outcome.Article!;
        var body = await ArticleQueries.DetailsOfAsync(db, created, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/articles/{created.Id}", body);
    }

    private static async Task<IResult> UpdateArticle(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await ArticleService.UpdateAsync(id, RequestOf(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        if (outcome.Conflicts is { } refused)
        {
            return Results.ValidationProblem(refused, statusCode: StatusCodes.Status409Conflict);
        }

        if (outcome.Changed)
        {
            return Details(context, await ArticleQueries.DetailsOfAsync(db, outcome.Article!, cancellationToken));
        }

        // A request that changed nothing answers the article as stored.
        return await ArticleQueries.FindDetailsAsync(db, id, cancellationToken) is { } current
            ? Details(context, current)
            : Preconditions.NotFound();
    }

    private static async Task<IResult> SetArticleActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await ArticleService.SetActiveAsync(id, RequestOf(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return refusal.ToResult();
        }

        return Details(context, await ArticleQueries.DetailsOfAsync(db, outcome.Article!, cancellationToken));
    }

    private static async Task<IResult> DeleteArticle(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await ArticleService.DeleteAsync(id, RequestOf(context.Request), context.User, db, time, loggers, cancellationToken);
        return outcome.Refusal is { } refusal ? refusal.ToResult() : Results.NoContent();
    }

    /// <summary>What the service needs of the request: the <c>If-Match</c> value, the content type and the body, read only when asked.</summary>
    private static ArticleRequest RequestOf(HttpRequest request) =>
        new(request.Headers.IfMatch.ToString(), request.HasJsonContentType(), cancellationToken => JsonBody.ReadObjectAsync(request, cancellationToken));

    /// <summary>The 200 answer with the details of an article and its ETag.</summary>
    private static IResult Details(HttpContext context, ArticleDetails body)
    {
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    /// <summary>Forwarder for the inventory service, which copies an article for its history diff (see <see cref="ArticleService.Copy"/>).</summary>
    internal static Article Copy(Article article) => ArticleService.Copy(article);
}
