using Kilian.Api.Categories;
using Kilian.Api.Vendors;

namespace Kilian.Api.Articles;

/// <summary>The <c>Article</c> schema of the API contract; <see cref="Etag"/> is what <c>If-Match</c> expects for actions from the list.</summary>
public sealed record ArticleResponse(
    Guid Id,
    int ArticleNumber,
    string Name,
    VendorRef Vendor,
    CategoryRef Category,
    decimal BuyingPrice,
    decimal SellingPrice,
    bool IsActive,
    string Etag)
{
    /// <summary><paramref name="article"/> must have its <see cref="Article.Vendor"/> and <see cref="Article.Category"/> loaded, with the category's parent for subcategories.</summary>
    public static ArticleResponse From(Article article) =>
        new(
            article.Id,
            article.ArticleNumber,
            article.Name,
            VendorRef.From(article.Vendor!),
            new CategoryRef(article.CategoryId, CategoryDisplayName.Of(article.Category!.Name, article.Category.Parent?.Name), article.Category.IsActive),
            article.BuyingPrice,
            article.SellingPrice,
            article.IsActive,
            Hosting.ETags.Format(article.RowVersion));
}
