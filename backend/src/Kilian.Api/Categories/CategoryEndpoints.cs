using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static Kilian.Api.Categories.CategoryQueries;
using static Kilian.Api.Categories.CategoryService;

namespace Kilian.Api.Categories;

/// <summary>
/// Category endpoints (data-model.md, research R5 and R6). The parent never changes. Every write is one transaction that
/// takes update locks in the order proceeds account, parent category, the category itself (see <see cref="RowLocks"/>), so
/// all writers of one family are serialised, and ends by bumping the ETag of the rest of the family (<see cref="CategoryFamily"/>).
/// </summary>
public static class CategoryEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Categories";

    public static IEndpointRouteBuilder MapCategories(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/categories");

        group.MapGet("/", ListCategories)
            .WithName("listCategories")
            .WithSummary("All categories in tree order (top-level by name, each followed by its subcategories by name)")
            .Produces<CategoryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.CategoriesView);

        group.MapPost("/", CreateCategory)
            .WithName("createCategory")
            .WithSummary("Add a top-level category or a subcategory beneath an active top-level category")
            .Produces<CategoryResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(CategoryInput)))
            .RequireAuthorization(Permissions.CategoriesManage);

        group.MapGet("/{id:guid}", GetCategory)
            .WithName("getCategory")
            .WithSummary("One category")
            .Produces<CategoryDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CategoriesView);

        group.MapPut("/{id:guid}", UpdateCategory)
            .WithName("updateCategory")
            .WithSummary("Change the name and the proceeds account of a category (the parent is fixed)")
            .Produces<CategoryResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(CategoryUpdateInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CategoriesManage);

        group.MapPut("/{id:guid}/active", SetCategoryActive)
            .WithName("setCategoryActive")
            .WithSummary("Deactivate or reactivate a category, with the parent/subcategory cascade")
            .Produces<CategoryStatusChange>()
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
            .RequireAuthorization(Permissions.CategoriesManage);

        group.MapDelete("/{id:guid}", DeleteCategory)
            .WithName("deleteCategory")
            .WithSummary("Permanently delete a category without subcategories")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CategoriesManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.Category, id, db, cancellationToken))
            .WithName("getCategoryHistory")
            .WithSummary("All history entries of a category, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CategoriesManage);

        return endpoints;
    }

    private static async Task<IResult> ListCategories(KilianDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await ListAsync(db, cancellationToken));

    private static async Task<IResult> GetCategory(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (await LoadRow(db, id, cancellationToken) is not { } row)
        {
            return Preconditions.NotFound();
        }

        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.CategoriesManage);
        var body = await ReadDetailsAsync(db, row, id, showActor, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> CreateCategory(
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

        var input = CategoryInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());

        var (category, parentName, refusal) = await CategoryService.CreateAsync(db, input, actor, time, logger, cancellationToken);
        if (refusal is not null)
        {
            return refusal.ToResult();
        }

        logger.LogInformation("Category {Id} {Event}", category!.Id, HistoryEvent.Created);

        var body = CategoryResponse.From(category, parentName, 0, 0);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/categories/{category.Id}", body);
    }

    private static async Task<IResult> UpdateCategory(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var current = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        var request = context.Request;
        if (current is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, current.RowVersion) is { } refusal)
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

        var input = CategoryUpdateInput.From(root);
        var errors = input.Validate(accountRequired: id != Category.CommissionId);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());

        var outcome = await CategoryService.UpdateAsync(db, id, current, input, rowVersion => Preconditions.Check(request, rowVersion) is null, actor, time, logger, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal.ToResult();
        }

        var saved = outcome.View!;
        if (outcome.Changed)
        {
            logger.LogInformation("Category {Id} {Event}", id, HistoryEvent.Changed);
        }

        var count = await db.Categories.AsNoTracking().CountAsync(c => c.ParentId == id, cancellationToken);
        var body = CategoryResponse.From(saved, outcome.ParentName, count, await CountActiveArticles(db, id, cancellationToken));
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> SetCategoryActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var current = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        var request = context.Request;
        if (current is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, current.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());

        var outcome = await CategoryService.SetActiveAsync(db, id, current, isActive, rowVersion => Preconditions.Check(request, rowVersion) is null, actor, time, logger, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal.ToResult();
        }

        var result = outcome.Result!;
        if (result.Changed.Count > 0)
        {
            var historyEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
            logger.LogInformation("Category {Id} {Event}, {CascadeCount} cascaded", id, historyEvent, result.Changed.Count - 1);
        }

        var body = new CategoryStatusChange(CategoryResponse.From(result.Target, result.ParentName, result.SubcategoryCount, await CountActiveArticles(db, id, cancellationToken)), result.Changed);
        context.Response.Headers.ETag = body.Category.Etag;
        return Results.Ok(body);
    }

    private static Task<IResult> DeleteCategory(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        Category? parent = null;
        return ResourceUpdatePipeline.DeleteAsync(context, db, time, loggers, id, new ResourceSpec<Category>
        {
            EntityType = HistoryEntityType.Category,
            LogCategory = LogCategory,
            // Lock order: parent, then the category itself. A concurrent create of a subcategory holds the same locks. The parent is read
            // before (without a lock) to know which row to lock first; a stale ETag or a missing row is refused after the locks.
            Load = async (_, _, ct) =>
            {
                var parentId = await db.Categories.AsNoTracking().Where(c => c.Id == id).Select(c => c.ParentId).FirstOrDefaultAsync(ct);
                parent = parentId is { } pid ? await db.LockAsync<Category>(pid, ct) : null;
                return await db.LockAsync<Category>(id, ct);
            },
            Exists = (_, _, ct) => db.Categories.AsNoTracking().AnyAsync(c => c.Id == id, ct),
            RowVersion = category => category.RowVersion,
            Log = (logger, categoryId, categoryEvent) => logger.LogInformation("Category {Id} {Event}", categoryId, categoryEvent),
            InTransaction = true,
            // The family bump belongs to the same save: anything in the family changes the rowversion of the top-level category.
            AfterSave = (_, category, ct) => CategoryFamily.BumpAsync(db, CategoryFamily.TopLevelId(category), id, ct),
        }, new DeleteSteps<Category>
        {
            Refuse = async (_, logger, category, ct) =>
            {
                if (id == Category.CommissionId)
                {
                    return BuiltInRefusal(logger, HistoryEvent.Deleted).ToResult();
                }

                var subcategories = await db.Categories.AsNoTracking().CountAsync(c => c.ParentId == id, ct);
                if (subcategories > 0)
                {
                    return InUse(logger, id, subcategories).ToResult();
                }

                // Research R12: articles of any status block the delete. The foreign key of the articles is the backstop (OnForeignKey).
                var articles = await db.Articles.AsNoTracking().CountAsync(a => a.CategoryId == id, ct);
                if (articles > 0)
                {
                    return HasArticles(logger, HistoryEvent.Deleted, id, articles).ToResult();
                }

                category.Parent = parent;
                // The built-in category has no account (feature 017).
                category.ProceedsAccount = category.ProceedsAccountId is { } accountId
                    ? await db.ProceedsAccounts.FirstAsync(a => a.Id == accountId, ct)
                    : null;
                return null;
            },
            Deleted = CategoryHistory.Deleted,
            // Backstop: a subcategory or an article was added although the parent is locked.
            OnForeignKey = async (_, logger, ct) =>
            {
                var count = await db.Categories.AsNoTracking().CountAsync(c => c.ParentId == id, ct);
                if (count > 0)
                {
                    return InUse(logger, id, count).ToResult();
                }

                var late = await db.Articles.AsNoTracking().CountAsync(a => a.CategoryId == id, ct);
                return late == 0 ? null : HasArticles(logger, HistoryEvent.Deleted, id, late).ToResult();
            },
        }, cancellationToken);
    }
}
