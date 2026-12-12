using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.ProceedsAccounts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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

    private sealed record Row(Category Category, ProceedsAccount Account, string? ParentName, int SubcategoryCount, int ActiveArticleCount)
    {
        public CategoryResponse ToResponse()
        {
            Category.ProceedsAccount = Account;
            return CategoryResponse.From(Category, ParentName, SubcategoryCount, ActiveArticleCount);
        }
    }

    private static async Task<IResult> ListCategories(KilianDbContext db, CancellationToken cancellationToken)
    {
        // One query: account by join, parent name by left join, subcategory and active article counts as correlated subqueries (research R9); tree order in the database.
        var rows = await db.Categories.AsNoTracking()
            .OrderBy(c => c.ParentId == null ? c.Name : c.Parent!.Name)
            .ThenBy(c => c.ParentId == null ? 0 : 1)
            .ThenBy(c => c.Name)
            .Select(c => new { Category = c, Account = c.ProceedsAccount!, ParentName = (string?)c.Parent!.Name, Count = db.Categories.Count(s => s.ParentId == c.Id), ArticleCount = db.Articles.Count(a => a.IsActive && (a.CategoryId == c.Id || a.Category!.ParentId == c.Id)) })
            .ToListAsync(cancellationToken);
        return Results.Ok(rows.Select(row => new Row(row.Category, row.Account, row.ParentName, row.Count, row.ArticleCount).ToResponse()));
    }

    private static async Task<Row?> LoadRow(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Categories.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { Category = c, Account = c.ProceedsAccount!, ParentName = (string?)c.Parent!.Name, Count = db.Categories.Count(s => s.ParentId == c.Id), ArticleCount = db.Articles.Count(a => a.IsActive && (a.CategoryId == c.Id || a.Category!.ParentId == c.Id)) })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : new Row(row.Category, row.Account, row.ParentName, row.Count, row.ArticleCount);
    }

    private static async Task<IResult> GetCategory(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (await LoadRow(db, id, cancellationToken) is not { } row)
        {
            return Preconditions.NotFound();
        }

        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.CategoriesManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Category, id, showActor, cancellationToken);

        CategoryRef? parent = null;
        if (row.Category.ParentId is { } parentId)
        {
            var top = await db.Categories.AsNoTracking().Where(c => c.Id == parentId).Select(c => new { c.Name, c.IsActive }).FirstAsync(cancellationToken);
            parent = new CategoryRef(parentId, top.Name, top.IsActive);
        }

        var subcategories = await db.Categories.AsNoTracking()
            .Where(c => c.ParentId == id)
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.IsActive })
            .ToListAsync(cancellationToken);
        var subs = subcategories.Select(c => new CategoryRef(c.Id, CategoryDisplayName.Of(c.Name, row.Category.Name), c.IsActive)).ToList();

        var body = CategoryDetails.From(row.ToResponse(), created, lastChanged, parent, subs);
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

        var name = input.TrimmedName!;
        var accountId = input.ProceedsAccountId!.Value;
        var parentId = input.ParentId;
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: account, then parent. Neither can be deleted or deactivated before this transaction ends.
            var account = await db.LockAsync<ProceedsAccount>(accountId, cancellationToken);
            var conflicts = new Dictionary<string, string[]>();
            if (account is null)
            {
                conflicts["proceedsAccountId"] = ["notFound"];
            }
            else if (!account.IsActive)
            {
                conflicts["proceedsAccountId"] = ["inactive"];
            }
            else if (account.Kind != AccountKind.Proceeds)
            {
                // Categories take proceeds accounts (4000 to 4999) only; asset accounts (2000 to 2999) belong to registers.
                conflicts["proceedsAccountId"] = ["accountKind"];
            }

            Category? parent = null;
            if (parentId is { } pid)
            {
                parent = await db.LockAsync<Category>(pid, cancellationToken);
                if (parent is null)
                {
                    conflicts["parentId"] = ["notFound"];
                }
                else if (parent.ParentId is not null)
                {
                    conflicts["parentId"] = ["notTopLevel"];
                }
                else if (!parent.IsActive)
                {
                    conflicts["parentId"] = ["inactive"];
                }
            }

            await AddDuplicateError(db, conflicts, null, parentId, name, cancellationToken);
            if (conflicts.Count > 0)
            {
                return new CreateOutcome(null, null, conflicts, 0);
            }

            // Research R12: a leaf with articles cannot become a parent. The parent row is locked above and an article takes a
            // shared lock on its category, so the count cannot change before this transaction ends.
            if (parent is not null && await db.Articles.AsNoTracking().CountAsync(a => a.CategoryId == parent.Id, cancellationToken) is var parentArticles and > 0)
            {
                return new CreateOutcome(null, null, null, parentArticles);
            }

            var category = new Category
            {
                Name = name,
                ParentId = parentId,
                Parent = parent,
                ProceedsAccountId = accountId,
                ProceedsAccount = account,
                NoCustomerDiscount = input.NoCustomerDiscount,
            };
            db.Categories.Add(category);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, category.Id, HistoryEvent.Created, CategoryHistory.Created(category)));
            try
            {
                // The unique index (ParentId, Name) is the backstop for a concurrent create of the same sibling name.
                await db.SaveChangesAsync(cancellationToken);
                await CategoryFamily.BumpAsync(db, CategoryFamily.TopLevelId(category), category.Id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new CreateOutcome(null, null, null, 0);
            }

            return new CreateOutcome(category, parent?.Name, null, 0);
        });

        if (outcome.HasArticles > 0)
        {
            return HasArticles(logger, HistoryEvent.Created, parentId!.Value, outcome.HasArticles);
        }

        if (outcome.Category is null)
        {
            var conflicts = outcome.Conflicts;
            if (conflicts is null)
            {
                db.ChangeTracker.Clear();
                conflicts = new Dictionary<string, string[]>();
                await AddDuplicateError(db, conflicts, null, parentId, name, cancellationToken);
                if (conflicts.Count == 0)
                {
                    throw new InvalidOperationException("A unique index refused the category, but no duplicate was found.");
                }
            }

            return Refused(logger, HistoryEvent.Created, conflicts);
        }

        var category = outcome.Category;
        logger.LogInformation("Category {Id} {Event}", category.Id, HistoryEvent.Created);

        var body = CategoryResponse.From(category, outcome.ParentName, 0, 0);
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
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var accountId = input.ProceedsAccountId!.Value;
        var accountChanges = accountId != current.ProceedsAccountId;
        var parentId = current.ParentId;
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: new account (only when it changes), then the parent, then the category itself.
            var newAccount = accountChanges ? await db.LockAsync<ProceedsAccount>(accountId, cancellationToken) : null;
            var parent = parentId is { } pid ? await db.LockAsync<Category>(pid, cancellationToken) : null;
            var category = await db.LockAsync<Category>(id, cancellationToken);
            if (category is null)
            {
                return new UpdateOutcome(null, null, Preconditions.NotFound(), false);
            }

            // Anything in the family bumps this rowversion, so a stale ETag is caught here, after the family is locked.
            if (Preconditions.Check(request, category.RowVersion) is { } stale)
            {
                return new UpdateOutcome(null, null, stale, false);
            }

            var oldAccount = await db.ProceedsAccounts.AsNoTracking().FirstAsync(a => a.Id == category.ProceedsAccountId, cancellationToken);
            var before = Copy(category, parent, oldAccount);
            var conflicts = new Dictionary<string, string[]>();
            if (accountChanges)
            {
                if (newAccount is null)
                {
                    conflicts["proceedsAccountId"] = ["notFound"];
                }
                else if (!newAccount.IsActive)
                {
                    conflicts["proceedsAccountId"] = ["inactive"];
                }
                else if (newAccount.Kind != AccountKind.Proceeds)
                {
                    conflicts["proceedsAccountId"] = ["accountKind"];
                }
            }

            await AddDuplicateError(db, conflicts, id, parentId, name, cancellationToken);
            if (conflicts.Count > 0)
            {
                return new UpdateOutcome(null, null, Refused(logger, HistoryEvent.Changed, conflicts), false);
            }

            var account = accountChanges ? newAccount! : oldAccount;
            category.Name = name;
            category.NoCustomerDiscount = input.NoCustomerDiscount;
            category.ProceedsAccountId = account.Id;
            if (accountChanges)
            {
                category.ProceedsAccount = newAccount;
            }

            var after = Copy(category, parent, account);
            var changes = CategoryHistory.Changed(before, after);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new UpdateOutcome(before, parent?.Name, null, false);
            }

            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, changes));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await CategoryFamily.BumpAsync(db, CategoryFamily.TopLevelId(category), id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new UpdateOutcome(null, null, await Gone(db, id, cancellationToken), false);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new UpdateOutcome(null, null, Refused(logger, HistoryEvent.Changed, new Dictionary<string, string[]> { ["name"] = ["duplicate"] }), false);
            }

            // SaveChanges refreshed the rowversion of the tracked entity; the family bump leaves this row alone.
            return new UpdateOutcome(Copy(category, parent, account), parent?.Name, null, true);
        });

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal;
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
        var parentId = current.ParentId;
        var ownAccountId = current.ProceedsAccountId;

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: own account, parent's account (both only to reactivate, so they stay active until the end), parent, then
            // the category itself and its subcategories. Every writer of the family takes the parent first, so they queue up.
            if (isActive)
            {
                await db.LockAsync<ProceedsAccount>(ownAccountId, cancellationToken);
                if (parentId is { } pid)
                {
                    var parentAccountId = await db.Categories.AsNoTracking().Where(c => c.Id == pid).Select(c => (Guid?)c.ProceedsAccountId).FirstOrDefaultAsync(cancellationToken);
                    if (parentAccountId is { } accountId && accountId != ownAccountId)
                    {
                        await db.LockAsync<ProceedsAccount>(accountId, cancellationToken);
                    }
                }
            }

            if (parentId is { } lockedParent)
            {
                await db.LockAsync<Category>(lockedParent, cancellationToken);
            }

            var target = await db.LockAsync<Category>(id, cancellationToken);
            if (target is null)
            {
                return new StatusOutcome(null, Preconditions.NotFound());
            }

            // Anything in the family bumps this rowversion, so a confirmation built on an outdated family is refused here.
            if (Preconditions.Check(request, target.RowVersion) is { } stale)
            {
                return new StatusOutcome(null, stale);
            }

            var topLevelId = CategoryFamily.TopLevelId(target);
            var family = await db.Categories.FromSqlRaw(
                    "SELECT * FROM [Categories] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} OR [ParentId] = {0}", topLevelId)
                .AsTracking()
                .ToListAsync(cancellationToken);
            var accountIds = family.Select(c => c.ProceedsAccountId).Distinct().ToList();
            var accounts = await db.ProceedsAccounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, cancellationToken);

            // Detached views (the tracked rows are never linked to accounts or parents, so EF cannot try to insert them) feed the
            // planner and the history; names are those of the time of the action.
            var top = family.Single(c => c.Id == topLevelId);
            var topView = new Category { Id = top.Id, Name = top.Name };
            Category View(Category category, bool active) => new()
            {
                Id = category.Id,
                Name = category.Name,
                ParentId = category.ParentId,
                Parent = category.ParentId is null ? null : topView,
                ProceedsAccountId = category.ProceedsAccountId,
                ProceedsAccount = accounts[category.ProceedsAccountId],
                IsActive = active,
                RowVersion = category.RowVersion,
            };

            var views = family.Select(c => View(c, c.IsActive)).ToList();
            var targetView = views.Single(c => c.Id == id);
            var plan = CategoryFamily.PlanStatus(targetView, views, isActive);
            if (plan.BlockedBy is { } blocking)
            {
                return new StatusOutcome(null, ReactivationBlocked(logger, id, blocking));
            }

            var subcategoryCount = family.Count(c => c.ParentId == id);
            if (plan.Changed.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new StatusOutcome(new StatusResult(targetView, targetView.Parent?.Name, [], subcategoryCount), null);
            }

            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            var at = time.GetUtcNow();
            foreach (var category in plan.Changed)
            {
                db.HistoryEntries.Add(CategoryHistory.StatusEntry(category, View(family.Single(c => c.Id == category.Id), isActive), targetView, at, actor.Id, actor.DisplayName));
                family.Single(c => c.Id == category.Id).IsActive = isActive;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await CategoryFamily.BumpAsync(db, topLevelId, id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new StatusOutcome(null, await Gone(db, id, cancellationToken));
            }

            // SaveChanges refreshed the rowversion of the tracked target; the family bump leaves that row alone.
            var tracked = family.Single(c => c.Id == id);
            var saved = View(tracked, tracked.IsActive);
            var changed = plan.Changed.Select(c => new CategoryRef(c.Id, CategoryDisplayName.Of(c.Name, c.Parent?.Name), isActive)).ToList();
            return new StatusOutcome(new StatusResult(saved, saved.Parent?.Name, changed, subcategoryCount), null);
        });

        if (outcome.Refusal is not null)
        {
            return outcome.Refusal;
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

    private static async Task<IResult> DeleteCategory(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Same order as the other writes (research R4): existence, If-Match presence, If-Match value.
        var current = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (current is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(context.Request, current.RowVersion) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var parentId = current.ParentId;

        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: parent, then the category itself. A concurrent create of a subcategory holds the same locks.
            var parent = parentId is { } pid ? await db.LockAsync<Category>(pid, cancellationToken) : null;
            var category = await db.LockAsync<Category>(id, cancellationToken);
            if (category is null)
            {
                return Preconditions.NotFound();
            }

            if (Preconditions.Check(context.Request, category.RowVersion) is { } stale)
            {
                return stale;
            }

            var subcategories = await db.Categories.AsNoTracking().CountAsync(c => c.ParentId == id, cancellationToken);
            if (subcategories > 0)
            {
                return InUse(logger, id, subcategories);
            }

            // Research R12: articles of any status block the delete. The foreign key of the articles is the backstop (see the catch below).
            var articles = await db.Articles.AsNoTracking().CountAsync(a => a.CategoryId == id, cancellationToken);
            if (articles > 0)
            {
                return HasArticles(logger, HistoryEvent.Deleted, id, articles);
            }

            category.Parent = parent;
            category.ProceedsAccount = await db.ProceedsAccounts.FirstAsync(a => a.Id == category.ProceedsAccountId, cancellationToken);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Deleted, CategoryHistory.Deleted(category)));
            db.Categories.Remove(category);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await CategoryFamily.BumpAsync(db, CategoryFamily.TopLevelId(category), id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await Gone(db, id, cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // Backstop: a subcategory or an article was added although the parent is locked.
                db.ChangeTracker.Clear();
                var count = await db.Categories.AsNoTracking().CountAsync(c => c.ParentId == id, cancellationToken);
                if (count > 0)
                {
                    return InUse(logger, id, count);
                }

                var late = await db.Articles.AsNoTracking().CountAsync(a => a.CategoryId == id, cancellationToken);
                if (late == 0)
                {
                    throw;
                }

                return HasArticles(logger, HistoryEvent.Deleted, id, late);
            }

            logger.LogInformation("Category {Id} {Event}", id, HistoryEvent.Deleted);
            return Results.NoContent();
        });

        return result;
    }

    private sealed record StatusResult(Category Target, string? ParentName, IReadOnlyList<CategoryRef> Changed, int SubcategoryCount);

    private sealed record StatusOutcome(StatusResult? Result, IResult? Refusal);

    private sealed record CreateOutcome(Category? Category, string? ParentName, Dictionary<string, string[]>? Conflicts, int HasArticles);

    private sealed record UpdateOutcome(Category? View, string? ParentName, IResult? Refusal, bool Changed);

    /// <summary>Adds the <c>name</c> <c>duplicate</c> error among the siblings (same parent, or among top-level categories); ignores capitalisation (column collation). <paramref name="ownId"/> is excluded.</summary>
    private static async Task AddDuplicateError(
        KilianDbContext db,
        Dictionary<string, string[]> errors,
        Guid? ownId,
        Guid? parentId,
        string name,
        CancellationToken cancellationToken)
    {
        if (await db.Categories.AsNoTracking().AnyAsync(c => c.ParentId == parentId && c.Name == name && c.Id != ownId, cancellationToken))
        {
            errors["name"] = ["duplicate"];
        }
    }

    private static async Task<IResult> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking().AnyAsync(c => c.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();

    /// <summary>A detached view for the history diff; the tracked entity is not linked to the snapshots.</summary>
    private static Category Copy(Category category, Category? parent, ProceedsAccount account) => new()
    {
        Id = category.Id,
        Name = category.Name,
        ParentId = category.ParentId,
        Parent = parent,
        ProceedsAccountId = account.Id,
        ProceedsAccount = account,
        IsActive = category.IsActive,
        NoCustomerDiscount = category.NoCustomerDiscount,
        RowVersion = category.RowVersion,
    };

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
            EntityType = HistoryEntityType.Category,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
    }

    private static IResult Refused(ILogger logger, HistoryEvent historyEvent, Dictionary<string, string[]> errors)
    {
        logger.LogInformation("Category {Event} refused, {Code}", historyEvent, string.Join(",", errors.Select(e => $"{e.Key}:{e.Value[0]}")));
        return Results.ValidationProblem(errors, statusCode: StatusCodes.Status409Conflict);
    }

    private static IResult ReactivationBlocked(ILogger logger, Guid id, ProceedsAccount account)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", id, HistoryEvent.Reactivated, "reactivationBlocked");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "reactivationBlocked",
                ["blockedBy"] = new Dictionary<string, object?>
                {
                    ["type"] = "proceedsAccount",
                    ["id"] = account.Id,
                    ["accountNumber"] = (int)account.AccountNumber,
                    ["name"] = account.Name,
                },
            });
    }

    private static IResult HasArticles(ILogger logger, HistoryEvent historyEvent, Guid id, int count)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", id, historyEvent, "hasArticles");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasArticles", ["count"] = count });
    }

    /// <summary>Active articles of one category, for a parent those of its subcategories (research R9); the list counts them in the list query.</summary>
    private static Task<int> CountActiveArticles(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Articles.AsNoTracking().CountAsync(a => a.IsActive && (a.CategoryId == id || a.Category!.ParentId == id), cancellationToken);

    private static IResult InUse(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "inUse");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "inUse", ["count"] = count });
    }
}
