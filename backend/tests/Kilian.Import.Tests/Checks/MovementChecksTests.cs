using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;

namespace Kilian.Import.Tests.Checks;

/// <summary>An old amount that kilian cannot store is blocking (valueOutOfRange, quantity part; kilian keeps at most three decimals and ±99999.999).</summary>
public sealed class MovementChecksTests
{
    private static LegacyMovementRow Row(int id, decimal? amount) =>
        new(id, 1, 4, 6, amount, new DateTime(2021, 1, 10, 9, 0, 0), null, null);

    [Fact]
    public void AmountsKilianCanStoreAreAccepted()
    {
        var findings = new Findings();

        MovementChecks.Run([Row(1, 99999.999m), Row(2, -99999.999m), Row(3, 0.5m), Row(4, null)], findings);

        Assert.Empty(findings.All);
    }

    [Fact]
    public void AmountAboveKilianLimitIsBlocking()
    {
        var findings = new Findings();

        MovementChecks.Run([Row(7, 100000m)], findings);

        var finding = Assert.Single(findings.All);
        Assert.Equal("valueOutOfRange", finding.Code);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Equal([7], finding.OldIds);
    }

    [Fact]
    public void AmountWithMoreThanThreeDecimalsIsBlocking()
    {
        var findings = new Findings();

        MovementChecks.Run([Row(8, 0.0001m)], findings);

        var finding = Assert.Single(findings.All);
        Assert.Equal("valueOutOfRange", finding.Code);
        Assert.True(findings.HasBlocking);
    }

    private static LegacyMovementRow ArticleRow(int id, int article, decimal? amount = 1m) =>
        new(id, article, 4, 6, amount, new DateTime(2021, 1, 10, 9, 0, 0), null, null);

    [Fact]
    public void RowsOfExistingArticlesAreAccepted()
    {
        var findings = new Findings();

        MovementChecks.RunArticles(MovementClassifier.ClassifyAll([ArticleRow(1, 5), ArticleRow(2, 6)]), new HashSet<int> { 5, 6 }, findings);

        Assert.Empty(findings.All);
    }

    [Fact]
    public void RowsOfAnUnknownArticleAreBlockingPerArticle()
    {
        var findings = new Findings();
        var rows = MovementClassifier.ClassifyAll([ArticleRow(1, 5), ArticleRow(2, 99), ArticleRow(3, 99), ArticleRow(4, 98)]);

        MovementChecks.RunArticles(rows, new HashSet<int> { 5 }, findings);

        Assert.Equal(2, findings.All.Count);
        var finding = findings.All.Single(item => item.Value == "99");
        Assert.Equal("movementUnknownArticle", finding.Code);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Equal([2, 3], finding.OldIds);
        Assert.True(findings.HasBlocking);
    }

    [Fact]
    public void SkippedRowsOfAnUnknownArticleAreIgnored()
    {
        var findings = new Findings();

        MovementChecks.RunArticles(MovementClassifier.ClassifyAll([ArticleRow(1, 99, 0m), ArticleRow(2, 99, null)]), new HashSet<int>(), findings);

        Assert.Empty(findings.All);
    }
}
