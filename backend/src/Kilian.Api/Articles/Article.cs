using Kilian.Api.Categories;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>
/// An article (Artikel). Table <c>Articles</c>. The column <c>ArticleNumber</c> (identity) stays in the database for the previous release; the model
/// keeps it as a shadow property and no code reads or writes it.
/// </summary>
public sealed class Article
{
    public const int NameMaxLength = 200;

    public const int ManufacturerNumberMaxLength = 50;

    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    /// <summary>Herstellerartikelnummer: optional, trimmed, unique per vendor ignoring capitalisation when set.</summary>
    public string? ManufacturerNumber { get; set; }

    public Guid VendorId { get; set; }

    public Vendor? Vendor { get; set; }

    public Guid CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>Greater than 0 and at most 99999.99, two decimal places. <c>null</c> only for a commission article (feature 017).</summary>
    public decimal? BuyingPrice { get; set; }

    /// <summary>
    /// Greater than 0 and at most 99999.99, two decimal places; may be below <see cref="BuyingPrice"/>. <c>null</c> only for a
    /// commission article whose price is entered at the till (feature 017).
    /// </summary>
    public decimal? SellingPrice { get; set; }

    /// <summary>Optional "Bewertung": 0.00 to 99999.99, two decimal places; <c>null</c> = none. The default valuation of new entries is <c>Valuation ?? BuyingPrice</c>.</summary>
    public decimal? Valuation { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag. Also bumped when only the EANs change.</summary>
    public byte[] RowVersion { get; set; } = [];

    public List<ArticleEan> Eans { get; set; } = [];
}
