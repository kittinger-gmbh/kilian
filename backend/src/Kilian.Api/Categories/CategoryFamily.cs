using Kilian.Api.Data;
using Kilian.Api.ProceedsAccounts;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Categories;

/// <summary>
/// A family is a top-level category and all of its subcategories (research R6). Every category write also bumps the
/// <c>rowversion</c> of the other members, so every member's ETag changes whenever anything in the family changes.
/// </summary>
public static class CategoryFamily
{
    /// <summary>The id of the top-level category of the family <paramref name="category"/> belongs to.</summary>
    public static Guid TopLevelId(Category category) => category.ParentId ?? category.Id;

    /// <summary>
    /// <c>UPDATE Categories SET Name = Name WHERE (Id = @topLevelId OR ParentId = @topLevelId) AND Id &lt;&gt; @id</c>, in the current
    /// transaction. SQL Server bumps the rowversion on any update, even with unchanged values. Call it after the write itself.
    /// Writers lock the top-level row first, so two writes of one family never bump each other's rows concurrently.
    /// </summary>
    public static Task BumpAsync(KilianDbContext db, Guid topLevelId, Guid id, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Categories SET Name = Name WHERE (Id = {topLevelId} OR ParentId = {topLevelId}) AND Id <> {id}",
            cancellationToken);

    /// <summary>
    /// What setting the status of <paramref name="target"/> to <paramref name="isActive"/> does (data-model.md, state transitions).
    /// <paramref name="family"/> is the top-level category and all its subcategories, including the target, each with its
    /// <see cref="Category.ProceedsAccount"/> set. Pure: nothing is modified.
    /// </summary>
    public static CategoryStatusPlan PlanStatus(Category target, IReadOnlyCollection<Category> family, bool isActive)
    {
        if (target.IsActive == isActive)
        {
            return new CategoryStatusPlan([], null);
        }

        if (!isActive)
        {
            // A parent takes its active subcategories with it; a subcategory only itself.
            var changed = new List<Category> { target };
            if (target.ParentId is null)
            {
                changed.AddRange(family.Where(c => c.ParentId == target.Id && c.IsActive));
            }

            return new CategoryStatusPlan(changed, null);
        }

        // Own account first, then the parent's (only when the parent is reactivated with the subcategory).
        if (target.ProceedsAccount is { IsActive: false } ownAccount)
        {
            return new CategoryStatusPlan([], ownAccount);
        }

        if (target.ParentId is { } parentId && family.FirstOrDefault(c => c.Id == parentId) is { IsActive: false } parent)
        {
            return parent.ProceedsAccount is { IsActive: false } parentAccount
                ? new CategoryStatusPlan([], parentAccount)
                : new CategoryStatusPlan([target, parent], null);
        }

        return new CategoryStatusPlan([target], null);
    }
}

/// <summary>The categories a status change touches (target first), or the deactivated account that blocks the reactivation (then nothing is touched).</summary>
public sealed record CategoryStatusPlan(IReadOnlyList<Category> Changed, ProceedsAccount? BlockedBy);
