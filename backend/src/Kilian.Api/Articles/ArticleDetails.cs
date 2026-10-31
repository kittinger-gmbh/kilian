using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>The <c>ArticleEan</c> schema: one EAN of an article and whether the database computed it as custom.</summary>
public sealed record ArticleEanResponse(string Ean, bool IsCustom)
{
    public static ArticleEanResponse From(ArticleEan ean) => new(ean.Ean, ean.IsCustom);
}

/// <summary>The <c>ArticleDetails</c> schema: an <see cref="ArticleResponse"/> plus its EANs and created and last-changed stamps.</summary>
public sealed record ArticleDetails(
    Guid Id,
    int ArticleNumber,
    string Name,
    VendorRef Vendor,
    CategoryRef Category,
    decimal BuyingPrice,
    decimal SellingPrice,
    bool IsActive,
    string Etag,
    IReadOnlyList<ArticleEanResponse> Eans,
    ChangeStamp Created,
    ChangeStamp LastChanged)
{
    /// <summary>The custom EAN first, then the others ascending.</summary>
    public static ArticleDetails From(ArticleResponse article, IEnumerable<ArticleEanResponse> eans, ChangeStamp created, ChangeStamp lastChanged) =>
        new(
            article.Id,
            article.ArticleNumber,
            article.Name,
            article.Vendor,
            article.Category,
            article.BuyingPrice,
            article.SellingPrice,
            article.IsActive,
            article.Etag,
            eans.OrderByDescending(ean => ean.IsCustom).ThenBy(ean => ean.Ean, StringComparer.Ordinal).ToList(),
            created,
            lastChanged);
}
