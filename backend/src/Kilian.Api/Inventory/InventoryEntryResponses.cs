using Kilian.Api.Articles;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Vendors;

namespace Kilian.Api.Inventory;

/// <summary>The <c>article</c> of an entry: the article as it is named in the count (a deactivated article stays counted).</summary>
public sealed record InventoryEntryArticle(Guid Id, string Name, bool IsActive, IReadOnlyList<string> Eans);

/// <summary>
/// The <c>InventoryEntry</c> schema (registered under that name in <c>OpenApiExtensions</c>): one counted article with the valuation used
/// for it. The actor names are shown to <c>inventory.manage</c> only, like the run's stamps.
/// </summary>
public sealed record InventoryEntryResponse(
    Guid Id,
    InventoryEntryArticle Article,
    VendorRef Vendor,
    decimal BuyingPrice,
    decimal Valuation,
    bool IsValuationAdjusted,
    decimal Quantity,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    string Etag)
{
    /// <param name="article">The entry's article with its vendor loaded.</param>
    public static InventoryEntryResponse From(InventoryEntry entry, Article article, bool showActor) => new(
        entry.Id,
        new InventoryEntryArticle(article.Id, article.Name, article.IsActive, ArticleEanResponse.InOrder(article.Eans).Select(e => e.Ean).ToList()),
        VendorRef.From(article.Vendor!),
        // Commission articles, the only ones without prices (feature 017), are never counted.
        article.BuyingPrice ?? throw new InvalidOperationException($"Article {article.Id} has no buying price."),
        entry.Valuation,
        entry.IsValuationAdjusted,
        entry.Quantity,
        new ChangeStamp(entry.CreatedAt, showActor ? entry.CreatedByName : null),
        new ChangeStamp(entry.LastChangedAt, showActor ? entry.LastChangedByName : null),
        ETags.Format(entry.RowVersion));
}

/// <summary>
/// The <c>InventoryEntrySaved</c> schema: the entry as stored, with <c>revaluedCount</c> (the other entries of open runs that took a
/// remembered valuation; always 0 for a scan). The members are the entry's, flat, as the contract's allOf flattens them.
/// </summary>
public sealed record InventoryEntrySavedResponse(
    Guid Id,
    InventoryEntryArticle Article,
    VendorRef Vendor,
    decimal BuyingPrice,
    decimal Valuation,
    bool IsValuationAdjusted,
    decimal Quantity,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    string Etag,
    int RevaluedCount)
{
    public static InventoryEntrySavedResponse From(InventoryEntryResponse entry, int revaluedCount) => new(
        entry.Id,
        entry.Article,
        entry.Vendor,
        entry.BuyingPrice,
        entry.Valuation,
        entry.IsValuationAdjusted,
        entry.Quantity,
        entry.Created,
        entry.LastChanged,
        entry.Etag,
        revaluedCount);
}

/// <summary>The <c>InventoryEntryPage</c> schema: one page of 25 entries, newest first, and the counts of the run.</summary>
public sealed record InventoryEntryPageResponse(
    IReadOnlyList<InventoryEntryResponse> Items,
    int Page,
    int PageSize,
    int PageCount,
    int MatchCount)
{
    /// <summary>Entries per page.</summary>
    public const int Size = 25;

    /// <summary>The number of pages for <paramref name="matchCount"/> entries: at least 1.</summary>
    public static int PageCountOf(int matchCount) => Math.Max(1, (matchCount + Size - 1) / Size);
}

/// <summary>The vendor of an <see cref="InventoryArticleResponse"/> with the calculation factor shown in the count dialog ("Kalkulation").</summary>
public sealed record InventoryArticleVendor(Guid Id, string Name, decimal CalculationFactor);

/// <summary>
/// The <c>InventoryArticle</c> schema: the article for the count dialog with its stored valuation, its default valuation and the basis of
/// that default (<c>valuation</c> or <c>buyingPrice</c>). <see cref="Etag"/> is sent back as <c>articleEtag</c> with "Bewertung merken".
/// </summary>
public sealed record InventoryArticleResponse(
    Guid Id,
    string Name,
    string? ManufacturerNumber,
    InventoryArticleVendor Vendor,
    string CategoryDisplayName,
    decimal BuyingPrice,
    decimal SellingPrice,
    decimal? Valuation,
    decimal DefaultValuation,
    string ValueBasis,
    bool IsActive,
    string Etag)
{
    /// <param name="article">The article with its vendor, its category and the category's parent loaded.</param>
    public static InventoryArticleResponse From(Article article)
    {
        var (value, basis) = Inventory.Valuation.DefaultFor(article);
        return new InventoryArticleResponse(
            article.Id,
            article.Name,
            article.ManufacturerNumber,
            new InventoryArticleVendor(article.Vendor!.Id, article.Vendor.Name, article.Vendor.CalculationFactor),
            Categories.CategoryDisplayName.Of(article.Category!.Name, article.Category.Parent?.Name),
            // Commission articles, the only ones without prices (feature 017), are never counted.
            article.BuyingPrice ?? throw new InvalidOperationException($"Article {article.Id} has no buying price."),
            article.SellingPrice ?? throw new InvalidOperationException($"Article {article.Id} has no selling price."),
            article.Valuation,
            value,
            InventoryEvaluationResponse.BasisName(basis),
            article.IsActive,
            ETags.Format(article.RowVersion));
    }
}
