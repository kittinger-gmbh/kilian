using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.Categories;

/// <summary>Display names (FR-018): the name for top-level categories, <c>{parent name} | {name}</c> for subcategories.</summary>
public static class CategoryDisplayName
{
    public static string Of(string name, string? parentName) => parentName is null ? name : $"{parentName} | {name}";
}

/// <summary>The <c>CategoryRef</c> schema: a category as shown inside another item.</summary>
public sealed record CategoryRef(Guid Id, string DisplayName, bool IsActive);

/// <summary>
/// The <c>Category</c> schema of the API contract; <see cref="Etag"/> changes whenever any category of the family changes.
/// <see cref="ActiveArticleCount"/> counts the active articles of the category, for a parent those of its subcategories (research R9).
/// Feature 017: <see cref="IsBuiltIn"/> is "Kommissionsware" itself; <see cref="IsCommission"/> also covers its subcategories.
/// </summary>
public sealed record CategoryResponse(
    Guid Id,
    string Name,
    string DisplayName,
    Guid? ParentId,
    ProceedsAccountRef? ProceedsAccount,
    bool IsActive,
    bool IsLeaf,
    int SubcategoryCount,
    int ActiveArticleCount,
    bool NoCustomerDiscount,
    bool IsBuiltIn,
    bool IsCommission,
    string Etag)
{
    /// <summary><paramref name="category"/> must have its <see cref="Category.ProceedsAccount"/> loaded when it has one (all but the built-in category); <paramref name="parentName"/> is <c>null</c> for top-level categories.</summary>
    public static CategoryResponse From(Category category, string? parentName, int subcategoryCount, int activeArticleCount) =>
        new(
            category.Id,
            category.Name,
            CategoryDisplayName.Of(category.Name, parentName),
            category.ParentId,
            category.ProceedsAccount is { } account ? ProceedsAccountRef.From(account) : null,
            category.IsActive,
            subcategoryCount == 0,
            subcategoryCount,
            activeArticleCount,
            category.NoCustomerDiscount,
            category.Id == Category.CommissionId,
            CommissionCategory.IsBuiltInOrCommission(category),
            Hosting.ETags.Format(category.RowVersion));
}

/// <summary>The <c>CategoryStatusChange</c> schema: the target and every category whose status the request changed (target first).</summary>
public sealed record CategoryStatusChange(CategoryResponse Category, IReadOnlyList<CategoryRef> Changed);

/// <summary>The <c>CategoryDetails</c> schema: a <see cref="CategoryResponse"/> plus created and last-changed stamps, the parent (subcategories) and the subcategories (parents).</summary>
public sealed record CategoryDetails(
    Guid Id,
    string Name,
    string DisplayName,
    Guid? ParentId,
    ProceedsAccountRef? ProceedsAccount,
    bool IsActive,
    bool IsLeaf,
    int SubcategoryCount,
    int ActiveArticleCount,
    bool NoCustomerDiscount,
    bool IsBuiltIn,
    bool IsCommission,
    string Etag,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    CategoryRef? Parent,
    IReadOnlyList<CategoryRef> Subcategories)
{
    public static CategoryDetails From(CategoryResponse category, ChangeStamp created, ChangeStamp lastChanged, CategoryRef? parent, IReadOnlyList<CategoryRef> subcategories) =>
        new(
            category.Id,
            category.Name,
            category.DisplayName,
            category.ParentId,
            category.ProceedsAccount,
            category.IsActive,
            category.IsLeaf,
            category.SubcategoryCount,
            category.ActiveArticleCount,
            category.NoCustomerDiscount,
            category.IsBuiltIn,
            category.IsCommission,
            category.Etag,
            created,
            lastChanged,
            parent,
            subcategories);
}
