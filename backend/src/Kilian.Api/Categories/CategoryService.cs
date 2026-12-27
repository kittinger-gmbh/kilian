using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.ProceedsAccounts;
using Microsoft.EntityFrameworkCore;
using static Kilian.Api.Categories.CategoryQueries;

namespace Kilian.Api.Categories;

/// <summary>
/// The transactions of the category writes: create, change and the status change with its cascade. Every one takes update locks in the
/// order proceeds account, parent category, the category itself (see <see cref="RowLocks"/>) and ends by bumping the ETag of the rest of
/// the family (<see cref="CategoryFamily"/>). Refusals are data (<see cref="DomainRefusal"/>, or the field conflicts of a 409 validation
/// problem); the endpoint answers them.
/// </summary>
internal static class CategoryService
{
    /// <summary>A refusal: a <see cref="DomainRefusal"/>, or the field conflicts that become a 409 validation problem.</summary>
    internal sealed record Answer(DomainRefusal? Refusal, Dictionary<string, string[]>? Conflicts = null)
    {
        internal IResult ToResult() => Conflicts is not null
            ? Results.ValidationProblem(Conflicts, statusCode: StatusCodes.Status409Conflict)
            : Refusal!.ToResult();
    }

    internal sealed record StatusResult(Category Target, string? ParentName, IReadOnlyList<CategoryRef> Changed, int SubcategoryCount);

    internal sealed record StatusOutcome(StatusResult? Result, Answer? Refusal);

    internal sealed record CreateOutcome(Category? Category, string? ParentName, Dictionary<string, string[]>? Conflicts, int HasArticles);

    internal sealed record UpdateOutcome(Category? View, string? ParentName, Answer? Refusal, bool Changed);

    /// <summary>The create transaction: the account and parent locks, the checks, then the category and its history entry.</summary>
    internal static async Task<(Category? Category, string? ParentName, Answer? Refusal)> CreateAsync(KilianDbContext db, CategoryInput input, CurrentUser actor, TimeProvider time, ILogger logger, CancellationToken cancellationToken)
    {
        var name = input.TrimmedName!;
        var accountId = input.ProceedsAccountId!.Value;
        var parentId = input.ParentId;

        var outcome = await db.InTransactionAsync(async transaction =>
        {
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
            else if (!CommissionCategory.AcceptsAccount(parentId, account.Kind))
            {
                // Categories take proceeds accounts (4000 to 4999), commission subcategories also clearing accounts (3000 to 3999); asset accounts (2000 to 2999) belong to registers.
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
            HistoryWriter.Add(db, HistoryEntityType.Category, category.Id, HistoryEvent.Created, actor, time.GetUtcNow(), CategoryHistory.Created(category));
            try
            {
                // The unique index (ParentId, Name) is the backstop for a concurrent create of the same sibling name.
                await db.SaveChangesAsync(cancellationToken);
                await CategoryFamily.BumpAsync(db, CategoryFamily.TopLevelId(category), category.Id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new CreateOutcome(null, null, null, 0);
            }

            return new CreateOutcome(category, parent?.Name, null, 0);
        }, cancellationToken);

        if (outcome.HasArticles > 0)
        {
            return (null, null, new Answer(HasArticles(logger, HistoryEvent.Created, parentId!.Value, outcome.HasArticles)));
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

            return (null, null, Refused(logger, HistoryEvent.Created, conflicts));
        }

        return (outcome.Category, outcome.ParentName, null);
    }

    /// <summary>The change transaction: the account, parent and category locks, the ETag under them, the checks, then the changes and their history entry.</summary>
    internal static async Task<UpdateOutcome> UpdateAsync(KilianDbContext db, Guid id, Category current, CategoryUpdateInput input, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, TimeProvider time, ILogger logger, CancellationToken cancellationToken)
    {
        var name = input.TrimmedName!;
        // The built-in category has no account and takes none (feature 017); validation requires one for every other category.
        var builtIn = id == Category.CommissionId;
        var accountId = input.ProceedsAccountId;
        var accountChanges = !builtIn && accountId != current.ProceedsAccountId;
        var parentId = current.ParentId;

        return await db.InTransactionAsync(async transaction =>
        {
            // Lock order: new account (only when it changes), then the parent, then the category itself.
            var newAccount = accountChanges ? await db.LockAsync<ProceedsAccount>(accountId!.Value, cancellationToken) : null;
            var parent = parentId is { } pid ? await db.LockAsync<Category>(pid, cancellationToken) : null;
            var category = await db.LockAsync<Category>(id, cancellationToken);
            if (category is null)
            {
                return new UpdateOutcome(null, null, new Answer(DomainRefusal.NotFound()), false);
            }

            // Anything in the family bumps this rowversion, so a stale ETag is caught here, after the family is locked.
            if (!rowVersionIsCurrent(category.RowVersion))
            {
                return new UpdateOutcome(null, null, new Answer(DomainRefusal.PreconditionFailed()), false);
            }

            // Only "kein Kundenrabatt" of the built-in category can change (FR-001, FR-002).
            if (builtIn && (!string.Equals(name, category.Name, StringComparison.Ordinal) || accountId is not null))
            {
                return new UpdateOutcome(null, null, new Answer(BuiltInRefusal(logger, HistoryEvent.Changed)), false);
            }

            // The built-in category has no account (feature 017).
            var oldAccount = category.ProceedsAccountId is { } oldAccountId
                ? await db.ProceedsAccounts.AsNoTracking().FirstAsync(a => a.Id == oldAccountId, cancellationToken)
                : null;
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
                else if (!CommissionCategory.AcceptsAccount(parentId, newAccount.Kind))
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
            category.ProceedsAccountId = account?.Id;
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

            HistoryWriter.Add(db, HistoryEntityType.Category, id, HistoryEvent.Changed, actor, time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await CategoryFamily.BumpAsync(db, CategoryFamily.TopLevelId(category), id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new UpdateOutcome(null, null, new Answer(gone), false);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new UpdateOutcome(null, null, Refused(logger, HistoryEvent.Changed, new Dictionary<string, string[]> { ["name"] = ["duplicate"] }), false);
            }

            // SaveChanges refreshed the rowversion of the tracked entity; the family bump leaves this row alone.
            return new UpdateOutcome(Copy(category, parent, account), parent?.Name, null, true);
        }, cancellationToken);
    }

    /// <summary>The status transaction: the account, parent, category and family locks, the ETag under them, the plan, then the cascade and its history entries.</summary>
    internal static async Task<StatusOutcome> SetActiveAsync(KilianDbContext db, Guid id, Category current, bool isActive, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, TimeProvider time, ILogger logger, CancellationToken cancellationToken)
    {
        var parentId = current.ParentId;
        var ownAccountId = current.ProceedsAccountId;

        return await db.InTransactionAsync(async transaction =>
        {
            // Lock order: own account, parent's account (both only to reactivate, so they stay active until the end), parent, then
            // the category itself and its subcategories. Every writer of the family takes the parent first, so they queue up.
            // The built-in category has no account to lock (feature 017).
            if (isActive)
            {
                if (ownAccountId is { } own)
                {
                    await db.LockAsync<ProceedsAccount>(own, cancellationToken);
                }

                if (parentId is { } pid)
                {
                    var parentAccountId = await db.Categories.AsNoTracking().Where(c => c.Id == pid).Select(c => c.ProceedsAccountId).FirstOrDefaultAsync(cancellationToken);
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
                return new StatusOutcome(null, new Answer(DomainRefusal.NotFound()));
            }

            // Anything in the family bumps this rowversion, so a confirmation built on an outdated family is refused here.
            if (!rowVersionIsCurrent(target.RowVersion))
            {
                return new StatusOutcome(null, new Answer(DomainRefusal.PreconditionFailed()));
            }

            // The built-in category is always active (FR-001).
            if (!isActive && target.Id == Category.CommissionId)
            {
                return new StatusOutcome(null, new Answer(BuiltInRefusal(logger, HistoryEvent.Deactivated)));
            }

            var topLevelId = CategoryFamily.TopLevelId(target);
            var family = await db.Categories.FromSqlRaw(
                    "SELECT * FROM [Categories] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} OR [ParentId] = {0}", topLevelId)
                .AsTracking()
                .ToListAsync(cancellationToken);
            var accountIds = family.Select(c => c.ProceedsAccountId).OfType<Guid>().Distinct().ToList();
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
                ProceedsAccount = category.ProceedsAccountId is { } accountId ? accounts[accountId] : null,
                IsActive = active,
                RowVersion = category.RowVersion,
            };

            var views = family.Select(c => View(c, c.IsActive)).ToList();
            var targetView = views.Single(c => c.Id == id);
            var plan = CategoryFamily.PlanStatus(targetView, views, isActive);
            if (plan.BlockedBy is { } blocking)
            {
                return new StatusOutcome(null, new Answer(ReactivationBlocked(logger, id, blocking)));
            }

            var subcategoryCount = family.Count(c => c.ParentId == id);
            if (plan.Changed.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new StatusOutcome(new StatusResult(targetView, targetView.Parent?.Name, [], subcategoryCount), null);
            }

            var at = time.GetUtcNow();
            foreach (var category in plan.Changed)
            {
                CategoryHistory.AddStatusEntry(db, category, View(family.Single(c => c.Id == category.Id), isActive), targetView, at, actor.Id, actor.DisplayName);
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
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new StatusOutcome(null, new Answer(gone));
            }

            // SaveChanges refreshed the rowversion of the tracked target; the family bump leaves that row alone.
            var tracked = family.Single(c => c.Id == id);
            var saved = View(tracked, tracked.IsActive);
            var changed = plan.Changed.Select(c => new CategoryRef(c.Id, CategoryDisplayName.Of(c.Name, c.Parent?.Name), isActive)).ToList();
            return new StatusOutcome(new StatusResult(saved, saved.Parent?.Name, changed, subcategoryCount), null);
        }, cancellationToken);
    }

    internal static async Task<DomainRefusal> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking().AnyAsync(c => c.Id == id, cancellationToken) ? DomainRefusal.PreconditionFailed() : DomainRefusal.NotFound();

    /// <summary>A detached view for the history diff; the tracked entity is not linked to the snapshots.</summary>
    private static Category Copy(Category category, Category? parent, ProceedsAccount? account) => new()
    {
        Id = category.Id,
        Name = category.Name,
        ParentId = category.ParentId,
        Parent = parent,
        ProceedsAccountId = account?.Id,
        ProceedsAccount = account,
        IsActive = category.IsActive,
        NoCustomerDiscount = category.NoCustomerDiscount,
        RowVersion = category.RowVersion,
    };

    private static Answer Refused(ILogger logger, HistoryEvent historyEvent, Dictionary<string, string[]> errors)
    {
        logger.LogInformation("Category {Event} refused, {Code}", historyEvent, string.Join(",", errors.Select(e => $"{e.Key}:{e.Value[0]}")));
        return new Answer(null, errors);
    }

    /// <summary>409 <c>builtInCategory</c>: "Kommissionsware" cannot be renamed, given an account, deactivated or deleted (FR-001, FR-002).</summary>
    internal static DomainRefusal BuiltInRefusal(ILogger logger, HistoryEvent historyEvent)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", Category.CommissionId, historyEvent, "builtInCategory");
        return DomainRefusal.Conflict("builtInCategory");
    }

    internal static DomainRefusal ReactivationBlocked(ILogger logger, Guid id, ProceedsAccount account)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", id, HistoryEvent.Reactivated, "reactivationBlocked");
        return DomainRefusal.Conflict("reactivationBlocked", new Dictionary<string, object?>
        {
            ["blockedBy"] = new Dictionary<string, object?>
            {
                ["type"] = "proceedsAccount",
                ["id"] = account.Id,
                ["accountNumber"] = (int)account.AccountNumber,
                ["name"] = account.Name,
            },
        });
    }

    internal static DomainRefusal HasArticles(ILogger logger, HistoryEvent historyEvent, Guid id, int count)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", id, historyEvent, "hasArticles");
        return DomainRefusal.Conflict("hasArticles", new Dictionary<string, object?> { ["count"] = count });
    }

    internal static DomainRefusal InUse(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Category {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "inUse");
        return DomainRefusal.Conflict("inUse", new Dictionary<string, object?> { ["count"] = count });
    }
}
