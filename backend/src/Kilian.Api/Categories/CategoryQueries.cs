using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Categories;

/// <summary>
/// The read models of the categories: the list rows with their counts, one row, the details with parent and subcategories, and the
/// duplicate check among siblings (research R9).
/// </summary>
internal static class CategoryQueries
{
    internal sealed record Row(Category Category, ProceedsAccount Account, string? ParentName, int SubcategoryCount, int ActiveArticleCount)
    {
        public CategoryResponse ToResponse()
        {
            Category.ProceedsAccount = Account;
            return CategoryResponse.From(Category, ParentName, SubcategoryCount, ActiveArticleCount);
        }
    }

    internal static async Task<IEnumerable<CategoryResponse>> ListAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        // One query: account by join, parent name by left join, subcategory and active article counts as correlated subqueries (research R9); tree order in the database.
        var rows = await db.Categories.AsNoTracking()
            .OrderBy(c => c.ParentId == null ? c.Name : c.Parent!.Name)
            .ThenBy(c => c.ParentId == null ? 0 : 1)
            .ThenBy(c => c.Name)
            .Select(c => new { Category = c, Account = c.ProceedsAccount!, ParentName = (string?)c.Parent!.Name, Count = db.Categories.Count(s => s.ParentId == c.Id), ArticleCount = db.Articles.Count(a => a.IsActive && (a.CategoryId == c.Id || a.Category!.ParentId == c.Id)) })
            .ToListAsync(cancellationToken);
        return rows.Select(row => new Row(row.Category, row.Account, row.ParentName, row.Count, row.ArticleCount).ToResponse());
    }

    internal static async Task<Row?> LoadRow(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Categories.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { Category = c, Account = c.ProceedsAccount!, ParentName = (string?)c.Parent!.Name, Count = db.Categories.Count(s => s.ParentId == c.Id), ArticleCount = db.Articles.Count(a => a.IsActive && (a.CategoryId == c.Id || a.Category!.ParentId == c.Id)) })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : new Row(row.Category, row.Account, row.ParentName, row.Count, row.ArticleCount);
    }

    /// <summary>The details of the category of <paramref name="row"/>: the history stamps, the parent and the subcategories.</summary>
    internal static async Task<CategoryDetails> ReadDetailsAsync(KilianDbContext db, Row row, Guid id, bool showActor, CancellationToken cancellationToken)
    {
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

        return CategoryDetails.From(row.ToResponse(), created, lastChanged, parent, subs);
    }

    /// <summary>Adds the <c>name</c> <c>duplicate</c> error among the siblings (same parent, or among top-level categories); ignores capitalisation (column collation). <paramref name="ownId"/> is excluded.</summary>
    internal static async Task AddDuplicateError(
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

    /// <summary>Active articles of one category, for a parent those of its subcategories (research R9); the list counts them in the list query.</summary>
    internal static Task<int> CountActiveArticles(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Articles.AsNoTracking().CountAsync(a => a.IsActive && (a.CategoryId == id || a.Category!.ParentId == id), cancellationToken);
}
