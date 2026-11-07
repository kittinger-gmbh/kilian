using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>The <c>ArticleEan</c> schema: one EAN of an article and whether the database computed it as custom.</summary>
public sealed record ArticleEanResponse(string Ean, bool IsCustom)
{
    public static ArticleEanResponse From(ArticleEan ean) => new(ean.Ean, ean.IsCustom);
}

/// <summary>The <c>ArticleDetails</c> schema: an <see cref="ArticleResponse"/> plus its EANs, created and last-changed stamps and its stock.</summary>
public sealed record ArticleDetails(
    Guid Id,
    string Name,
    string? ManufacturerNumber,
    VendorRef Vendor,
    CategoryRef Category,
    decimal BuyingPrice,
    decimal SellingPrice,
    decimal? Valuation,
    bool IsActive,
    decimal StockTotal,
    string Etag,
    IReadOnlyList<ArticleEanResponse> Eans,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    ArticleStockDetails Stock)
{
    /// <summary>The custom EAN first, then the others ascending.</summary>
    public static ArticleDetails From(
        ArticleResponse article,
        decimal? valuation,
        IEnumerable<ArticleEanResponse> eans,
        ChangeStamp created,
        ChangeStamp lastChanged,
        ArticleStockDetails stock) =>
        new(
            article.Id,
            article.Name,
            article.ManufacturerNumber,
            article.Vendor,
            article.Category,
            article.BuyingPrice,
            article.SellingPrice,
            valuation,
            article.IsActive,
            article.StockTotal,
            article.Etag,
            eans.OrderByDescending(ean => ean.IsCustom).ThenBy(ean => ean.Ean, StringComparer.Ordinal).ToList(),
            created,
            lastChanged,
            stock);
}
