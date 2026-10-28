using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.Categories;

/// <summary>A category (Kategorie), top-level or subcategory. Table <c>Categories</c>. The parent never changes.</summary>
public sealed class Category
{
    public const int NameMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    /// <summary><c>null</c> for a top-level category; otherwise an (active, top-level) category at creation.</summary>
    public Guid? ParentId { get; set; }

    public Category? Parent { get; set; }

    public List<Category> Subcategories { get; set; } = [];

    public Guid ProceedsAccountId { get; set; }

    public ProceedsAccount? ProceedsAccount { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
