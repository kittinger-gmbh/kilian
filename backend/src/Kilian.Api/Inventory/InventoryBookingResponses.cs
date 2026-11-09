namespace Kilian.Api.Inventory;

/// <summary>The <c>article</c> of a negative-stock line of the booking preview.</summary>
public sealed record BookingPreviewArticle(Guid Id, string Name);

/// <summary>One article of the <c>negativeStock</c> of the booking preview.</summary>
public sealed record BookingPreviewNegativeStock(BookingPreviewArticle Article, decimal LowestStock);

/// <summary>The <c>BookingPreview</c> schema (registered under that name in <c>OpenApiExtensions</c>).</summary>
public sealed record BookingPreviewResponse(int ArticleCount, decimal ValueChange, IReadOnlyList<BookingPreviewNegativeStock> NegativeStock);
