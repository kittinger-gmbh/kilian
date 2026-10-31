using Kilian.Api.Categories;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>An article (Artikel). Table <c>Articles</c>. The number is assigned by the database and never reused.</summary>
public sealed class Article
{
    public const int NameMaxLength = 200;

    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Assigned by the database on insert (identity); never changes, never reused.</summary>
    public int ArticleNumber { get; set; }

    public string Name { get; set; } = "";

    public Guid VendorId { get; set; }

    public Vendor? Vendor { get; set; }

    public Guid CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>Greater than 0 and at most 99999.99, two decimal places.</summary>
    public decimal BuyingPrice { get; set; }

    /// <summary>Greater than 0 and at most 99999.99, two decimal places; may be below <see cref="BuyingPrice"/>.</summary>
    public decimal SellingPrice { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag. Also bumped when only the EANs change.</summary>
    public byte[] RowVersion { get; set; } = [];

    public List<ArticleEan> Eans { get; set; } = [];
}
