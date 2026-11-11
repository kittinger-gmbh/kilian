using Kilian.Import.Legacy;
using Kilian.Import.Mapping;

namespace Kilian.Import.Checks;

/// <summary>The old data without the skipped articles.</summary>
/// <param name="Data">The old data with the skipped articles, their movement rows and their stocktake prices removed.</param>
/// <param name="SkippedArticleIds">The old ids of the skipped articles, ascending.</param>
public sealed record ArticleSkipResult(LegacyData Data, IReadOnlyList<int> SkippedArticleIds);

/// <summary>
/// <c>--skip-blocked-articles</c>: leaves out every old article that has a blocking finding of its own, so the rest can be imported
/// while the data is still being fixed. Blocking findings about vendors, categories, places or movements are not article findings and
/// keep blocking the run.
/// </summary>
public static class ArticleSkipping
{
    /// <summary>
    /// Finds the articles with article-level blocking findings (the article rules, invalid EANs, and EANs shared between articles that
    /// are not merged; all articles that carry a shared EAN are skipped), records one <see cref="FindingSeverity.Skipped"/> finding per
    /// such finding, and returns the data without these articles, their movement rows and their stocktake prices.
    /// </summary>
    /// <param name="data">All old data.</param>
    /// <param name="findings">Receives the skipped findings.</param>
    public static ArticleSkipResult Apply(LegacyData data, Findings findings)
    {
        // The checks run on a scratch collector: the real run repeats them on the remaining data, so that nothing is reported twice.
        var scratch = new Findings();
        Checks.RunArticleChecks(data, scratch);
        var vendors = VendorMerge.Merge(data.Vendors, data.Articles, scratch);
        var groups = ArticleMerge.Merge(data.Articles, vendors, scratch);
        EanChecks.Run(data.Articles, ArticleMerge.GroupOfArticle(groups), scratch);

        var skippable = scratch.Of(FindingSeverity.Blocking).Where(finding => finding.ArticleLevel).ToList();
        foreach (var finding in skippable)
        {
            findings.Add(finding with { Severity = FindingSeverity.Skipped });
        }

        var skipped = skippable.SelectMany(finding => finding.OldIds).ToHashSet();
        var remaining = data with
        {
            Articles = data.Articles.Where(article => !skipped.Contains(article.OldId)).ToList(),
            Movements = data.Movements.Where(row => !skipped.Contains(row.ArticleOldId)).ToList(),
            StocktakePrices = data.StocktakePrices.Where(price => !skipped.Contains(price.ArticleOldId)).ToList(),
        };
        return new ArticleSkipResult(remaining, skipped.Order().ToList());
    }
}
