using Kilian.Import.Checks;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Checks;

/// <summary>EAN checks: invalid EANs are blocking, an EAN on articles of different merge groups is blocking (research R7).</summary>
public sealed class EanChecksTests
{
    private static Findings Run(IReadOnlyList<Kilian.Import.Legacy.LegacyArticle> articles, IReadOnlyDictionary<int, int>? groups = null)
    {
        var findings = new Findings();
        EanChecks.Run(articles, groups ?? new Dictionary<int, int>(), findings);
        return findings;
    }

    [Fact]
    public void InvalidFormatIsBlockingWithTheReason()
    {
        var finding = Assert.Single(Run([Fixtures.Article(1, ean: "4037846136569_m")]).All);

        Assert.Equal("eanInvalid", finding.Code);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Equal(new[] { 1 }, finding.OldIds);
        Assert.Equal("4037846136569_m", finding.Value);
        Assert.Contains("Zeichen", finding.Message);
    }

    [Fact]
    public void InvalidLengthIsBlockingWithTheReason()
    {
        var finding = Assert.Single(Run([Fixtures.Article(1, ean: "060450")]).All);

        Assert.Equal("eanInvalid", finding.Code);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Contains("Länge", finding.Message);
    }

    [Fact]
    public void InvalidCheckDigitIsBlockingWithTheReason()
    {
        var finding = Assert.Single(Run([Fixtures.Article(1, ean: "2099999000276")]).All);

        Assert.Equal("eanInvalid", finding.Code);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Contains("Prüfziffer", finding.Message);
    }

    [Fact]
    public void TwelveDigitUpcIsValidAndNormalisedWithLeadingZero()
    {
        Assert.Equal("0036000291452", EanChecks.Normalise("036000291452"));
        Assert.Empty(Run([Fixtures.Article(1, ean: "036000291452")]).All);
    }

    [Fact]
    public void EmptyEanIsNoEanAndNoFinding()
    {
        Assert.Empty(Run([Fixtures.Article(1, ean: ""), Fixtures.Article(2, ean: "   "), Fixtures.Article(3, ean: null)]).All);
        Assert.Null(EanChecks.Normalise(null));
        Assert.Null(EanChecks.Normalise("  "));
    }

    [Fact]
    public void SameEanOnArticlesOfDifferentMergeGroupsIsBlockingWithEveryArticle()
    {
        var groups = new Dictionary<int, int> { [1] = 1, [2] = 2 };

        var finding = Assert.Single(Run([Fixtures.Article(1, ean: "4037846136569"), Fixtures.Article(2, ean: "4037846136569")], groups).All);

        Assert.Equal("eanShared", finding.Code);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Equal(new[] { 1, 2 }, finding.OldIds);
        Assert.Equal("4037846136569", finding.Value);
    }

    [Fact]
    public void SameEanInsideOneMergeGroupIsNotAFinding()
    {
        var groups = new Dictionary<int, int> { [1] = 1, [2] = 1 };

        Assert.Empty(Run([Fixtures.Article(1, ean: "4037846136569"), Fixtures.Article(2, ean: "4037846136569")], groups).All);
    }
}
