using System.Text.Json.Serialization;
using Kilian.Api.Categories;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>
/// The <c>Article</c> schema of the API contract; <see cref="Etag"/> is what <c>If-Match</c> expects for actions from the list.
/// <see cref="StockTotal"/> is the stock over all locations, <c>null</c> for a commission article, which has none; <see cref="StockAtLocation"/> is present only with <c>stockLocationId</c>.
/// <see cref="CustomerDiscountEligible"/> is <c>false</c> when its category or the parent category is marked "kein Kundenrabatt" (R11).
/// <see cref="IsCommission"/> marks a commission article (feature 017); only those may have no <see cref="BuyingPrice"/> or <see cref="SellingPrice"/>.
/// </summary>
public sealed record ArticleResponse(
    Guid Id,
    string Name,
    string? ManufacturerNumber,
    VendorRef Vendor,
    CategoryRef Category,
    decimal? BuyingPrice,
    decimal? SellingPrice,
    bool IsActive,
    decimal? StockTotal,
    bool CustomerDiscountEligible,
    bool IsCommission,
    string Etag,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? StockAtLocation = null)
{
    /// <summary><paramref name="article"/> must have its <see cref="Article.Vendor"/> and <see cref="Article.Category"/> loaded, with the category's parent for subcategories.</summary>
    public static ArticleResponse From(Article article, decimal stockTotal, decimal? stockAtLocation = null) =>
        new(
            article.Id,
            article.Name,
            article.ManufacturerNumber,
            VendorRef.From(article.Vendor!),
            new CategoryRef(article.CategoryId, CategoryDisplayName.Of(article.Category!.Name, article.Category.Parent?.Name), article.Category.IsActive),
            article.BuyingPrice,
            article.SellingPrice,
            article.IsActive,
            CommissionCategory.IsCommission(article.Category!) ? null : stockTotal,
            CustomerDiscountRule.IsEligible(article.Category!),
            CommissionCategory.IsCommission(article.Category!),
            Hosting.ETags.Format(article.RowVersion),
            stockAtLocation);
}
