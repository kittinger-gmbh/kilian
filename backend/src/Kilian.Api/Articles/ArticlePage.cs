namespace Kilian.Api.Articles;

/// <summary>
/// The <c>ArticlePage</c> schema: one page of at most 50 articles and the counts (contracts/openapi.yaml, research R4). <see cref="Page"/> is
/// the page actually returned: a page beyond the last one returns the last page. <see cref="PageCount"/> is at least 1, also without matches.
/// </summary>
public sealed record ArticlePage(
    IReadOnlyList<ArticleResponse> Items,
    int Page,
    int PageSize,
    int PageCount,
    int MatchCount,
    int TotalCount)
{
    /// <summary>Articles per page.</summary>
    public const int Size = 50;

    /// <summary>The number of pages for <paramref name="matchCount"/> matches: at least 1.</summary>
    public static int PageCountOf(int matchCount) => Math.Max(1, (matchCount + Size - 1) / Size);

    /// <summary>The page of <paramref name="items"/>; <paramref name="page"/> is the page already clamped to the last page.</summary>
    public static ArticlePage Of(IReadOnlyList<ArticleResponse> items, int page, int matchCount, int totalCount) =>
        new(items, page, Size, PageCountOf(matchCount), matchCount, totalCount);
}
