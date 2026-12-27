using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>The <c>ArticleEan</c> schema: one EAN of an article, whether the database computed it as custom, and whether it is the article's main EAN.</summary>
public sealed record ArticleEanResponse(string Ean, bool IsCustom, bool IsMain)
{
    public static ArticleEanResponse From(ArticleEan ean) => new(ean.Ean, ean.IsCustom, ean.IsMain);

    /// <summary>The main EAN first, then the others by insertion order (<c>AddedOrder</c>).</summary>
    public static IReadOnlyList<ArticleEanResponse> InOrder(IEnumerable<ArticleEan> eans) =>
        eans.OrderByDescending(e => e.IsMain).ThenBy(e => e.AddedOrder).Select(From).ToList();
}

/// <summary>The <c>ArticleDetails</c> schema: an <see cref="ArticleResponse"/> plus its EANs, created and last-changed stamps and its stock.</summary>
public sealed record ArticleDetails(
    Guid Id,
    string Name,
    string? ManufacturerNumber,
    VendorRef Vendor,
    CategoryRef Category,
    decimal? BuyingPrice,
    decimal? SellingPrice,
    decimal? Valuation,
    bool IsActive,
    decimal? StockTotal,
    bool CustomerDiscountEligible,
    bool IsCommission,
    string Etag,
    IReadOnlyList<ArticleEanResponse> Eans,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    ArticleStockDetails Stock)
{
    /// <summary>The EANs as given: use <see cref="ArticleEanResponse.InOrder"/> (main first, then by insertion order).</summary>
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
            article.CustomerDiscountEligible,
            article.IsCommission,
            article.Etag,
            eans.ToList(),
            created,
            lastChanged,
            stock);
}
