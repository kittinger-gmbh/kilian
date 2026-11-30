using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Checks;

/// <summary><c>--skip-blocked-articles</c>: articles with article-level blocking findings are left out, nothing else (feature 009).</summary>
public sealed class ArticleSkippingTests
{
    [Fact]
    public void ArticlesWithBlockingFindingsAreRemovedWithTheirMovementsAndStocktakePrices()
    {
        var movement = new LegacyMovementRow(1, 2, 1, 5, 3m, Fixtures.Created, null, null);
        var keptMovement = movement with { OldId = 2, ArticleOldId = 1 };
        var data = Fixtures.Data(
            articles: [Fixtures.Article(1), Fixtures.Article(2, ean: "4037846136569_m"), Fixtures.Article(3, sell: null)],
            movements: [movement, keptMovement],
            stocktakePrices: [Fixtures.Stocktake(2, 1m, Fixtures.Created), Fixtures.Stocktake(1, 1m, Fixtures.Created)]);
        var findings = new Findings();

        var result = ArticleSkipping.Apply(data, findings);

        Assert.Equal(new[] { 2, 3 }, result.SkippedArticleIds);
        Assert.Equal(new[] { 1 }, result.Data.Articles.Select(article => article.OldId));
        Assert.Equal(new[] { 2 }, result.Data.Movements.Select(row => row.OldId));
        Assert.Equal(new[] { 1 }, result.Data.StocktakePrices.Select(price => price.ArticleOldId));
        Assert.False(findings.HasBlocking);
        Assert.Equal(new[] { "articleNoSellingPrice", "eanInvalid" }, findings.Of(FindingSeverity.Skipped).Select(finding => finding.Code));
    }

    [Fact]
    public void AnEanSharedByDifferentArticlesSkipsAllOfThem()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(1, ean: "4006381333931"), Fixtures.Article(2, ean: "4006381333931"), Fixtures.Article(3)]);

        var result = ArticleSkipping.Apply(data, new Findings());

        Assert.Equal(new[] { 1, 2 }, result.SkippedArticleIds);
    }

    [Fact]
    public void AValueOutOfRangeOfAnArticleIsSkippedButOneOfAVendorIsNot()
    {
        var data = Fixtures.Data(
            vendors: [Fixtures.Vendor(1, factor: 12m)],
            articles: [Fixtures.Article(1, sell: 100000m), Fixtures.Article(2)]);
        var findings = new Findings();

        var result = ArticleSkipping.Apply(data, findings);

        Assert.Equal(new[] { 1 }, result.SkippedArticleIds);
        Assert.Equal(new[] { 2 }, result.Data.Articles.Select(article => article.OldId));

        // The vendor factor is not an article finding: the checks of the remaining data still report it as blocking.
        var remaining = new Findings();
        Checks_RunArticleChecks(result.Data, remaining);
        Assert.Contains(remaining.All, finding => finding.Severity == FindingSeverity.Blocking && finding.Code == "valueOutOfRange");
    }

    [Fact]
    public void CleanDataIsUnchanged()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(1), Fixtures.Article(2)]);
        var findings = new Findings();

        var result = ArticleSkipping.Apply(data, findings);

        Assert.Empty(result.SkippedArticleIds);
        Assert.Equal(2, result.Data.Articles.Count);
        Assert.Empty(findings.All);
    }

    private static void Checks_RunArticleChecks(LegacyData data, Findings findings) =>
        Kilian.Import.Checks.Checks.RunArticleChecks(data, findings);
}
