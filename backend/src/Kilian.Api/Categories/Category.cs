using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.Categories;

/// <summary>A category (Kategorie), top-level or subcategory. Table <c>Categories</c>. The parent never changes.</summary>
public sealed class Category
{
    public const int NameMaxLength = 100;

    /// <summary>Feature 017: the built-in category "Kommissionsware", seeded by the migration (research R1); see <see cref="CommissionCategory"/>.</summary>
    public static readonly Guid CommissionId = new("00000000-0000-7000-8000-000000000101");

    /// <summary>The name of the built-in category.</summary>
    public const string CommissionName = "Kommissionsware";

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    /// <summary><c>null</c> for a top-level category; otherwise an (active, top-level) category at creation.</summary>
    public Guid? ParentId { get; set; }

    public Category? Parent { get; set; }

    public List<Category> Subcategories { get; set; } = [];

    /// <summary><c>null</c> only for the built-in category <see cref="CommissionId"/> (database <c>CHECK</c>).</summary>
    public Guid? ProceedsAccountId { get; set; }

    public ProceedsAccount? ProceedsAccount { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Feature 015: products of this category (and its subcategories) get no customer discount.</summary>
    public bool NoCustomerDiscount { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
