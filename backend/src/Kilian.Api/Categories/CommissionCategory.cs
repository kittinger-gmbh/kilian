using System.Linq.Expressions;
using Kilian.Api.Data;
using Kilian.Api.ProceedsAccounts;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Categories;

/// <summary>
/// Commission goods (feature 017, research R1 and R2). "Kommissionsware" is one built-in top-level category with the fixed id
/// <see cref="Category.CommissionId"/>. What is commission goods is never stored or compared by name: it is every subcategory of that
/// category, and with it every article in one of them. Every query and check uses this one rule.
/// </summary>
public static class CommissionCategory
{
    private static readonly Func<Category, bool> Compiled;

    static CommissionCategory()
    {
        IsCommissionExpression = category => category.ParentId == Category.CommissionId;
        Compiled = IsCommissionExpression.Compile();
    }

    /// <summary>The rule as a query expression.</summary>
    public static Expression<Func<Category, bool>> IsCommissionExpression { get; }

    /// <summary>Whether <paramref name="category"/> is "Kommissionsware" itself or one of its subcategories; what the API calls <c>isCommission</c> of a category.</summary>
    public static bool IsBuiltInOrCommission(Category category) => category.Id == Category.CommissionId || IsCommission(category);

    /// <summary>Whether a category may book on <paramref name="kind"/>: proceeds accounts everywhere, Verrechnungskonten only for commission subcategories.</summary>
    public static bool AcceptsAccount(Guid? parentId, AccountKind kind) =>
        kind == AccountKind.Proceeds || (kind == AccountKind.Clearing && parentId == Category.CommissionId);

    /// <summary>Whether <paramref name="category"/> is a subcategory of "Kommissionsware"; an article of it is a commission article.</summary>
    public static bool IsCommission(Category category) => Compiled(category);

    /// <summary>
    /// The ids among <paramref name="articleIds"/> whose article is a commission article, read in the caller's transaction with the same rule as
    /// <see cref="IsCommissionExpression"/>: one query, no article is loaded.
    /// </summary>
    public static async Task<HashSet<Guid>> ArticleIdsAsync(KilianDbContext db, IEnumerable<Guid> articleIds, CancellationToken cancellationToken)
    {
        var ids = articleIds.Distinct().ToList();
        var commissionCategories = db.Categories.AsNoTracking().Where(IsCommissionExpression).Select(c => c.Id);
        var found = await db.Articles.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && commissionCategories.Contains(a.CategoryId))
            .Select(a => a.Id).ToListAsync(cancellationToken);
        return found.ToHashSet();
    }
}
