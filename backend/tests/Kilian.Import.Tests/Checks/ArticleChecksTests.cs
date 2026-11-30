using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Tests.Support;
using static Kilian.Import.Checks.Checks;

namespace Kilian.Import.Tests.Checks;

/// <summary>Blocking article, category and value checks on every old article, before merging (data-model "Checks", research R7).</summary>
public sealed class ArticleChecksTests
{
    private static Findings Run(LegacyData data)
    {
        var findings = new Findings();
        RunArticleChecks(data, findings);
        return findings;
    }

    private static IReadOnlyList<Finding> WithCode(Findings findings, string code) =>
        findings.All.Where(finding => finding.Code == code).ToList();

    [Fact]
    public void CleanDataHasNoFindings()
    {
        var findings = Run(Fixtures.Data(articles: [Fixtures.Article(1, ean: "4037846136569")]));

        Assert.Empty(findings.All);
    }

    [Fact]
    public void ArticleWithoutOrUnknownVendorIsBlocking()
    {
        var findings = Run(Fixtures.Data(articles: [Fixtures.Article(1, vendor: null), Fixtures.Article(2, vendor: 99)]));

        var found = WithCode(findings, "articleNoVendor");
        Assert.Equal(new[] { 1, 2 }, found.Select(finding => finding.OldIds.Single()));
        Assert.All(found, finding => Assert.Equal(FindingSeverity.Blocking, finding.Severity));
    }

    [Fact]
    public void ArticleWithoutOrUnknownCategoryIsBlocking()
    {
        var findings = Run(Fixtures.Data(articles: [Fixtures.Article(1, category: null), Fixtures.Article(2, category: 99)]));

        var found = WithCode(findings, "articleNoCategory");
        Assert.Equal(new[] { 1, 2 }, found.Select(finding => finding.OldIds.Single()));
        Assert.All(found, finding => Assert.Equal(FindingSeverity.Blocking, finding.Severity));
    }

    [Fact]
    public void ArticleWithoutNameAfterCleaningIsBlocking()
    {
        var findings = Run(Fixtures.Data(articles: [Fixtures.Article(1, name: "   "), Fixtures.Article(2, name: "\u0001\u0002")]));

        var found = WithCode(findings, "articleNoName");
        Assert.Equal(new[] { 1, 2 }, found.Select(finding => finding.OldIds.Single()));
        Assert.All(found, finding => Assert.Equal(FindingSeverity.Blocking, finding.Severity));
    }

    [Fact]
    public void ArticleWithoutSellingPriceOrWithZeroIsBlocking()
    {
        var findings = Run(Fixtures.Data(articles: [Fixtures.Article(1, sell: null), Fixtures.Article(2, sell: 0m)]));

        var found = WithCode(findings, "articleNoSellingPrice");
        Assert.Equal(new[] { 1, 2 }, found.Select(finding => finding.OldIds.Single()));
        Assert.All(found, finding => Assert.Equal(FindingSeverity.Blocking, finding.Severity));
    }

    [Fact]
    public void ArticleInCategoryWithSubCategoriesIsBlockingButArticleInSubCategoryIsNot()
    {
        var data = Fixtures.Data(
            categories: [Fixtures.Category(10), Fixtures.Category(11, parent: 10)],
            articles: [Fixtures.Article(1, category: 10), Fixtures.Article(2, category: 11)]);

        var found = WithCode(Run(data), "articleInParentCategory");
        var finding = Assert.Single(found);
        Assert.Equal(new[] { 1 }, finding.OldIds);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
    }

    [Fact]
    public void CategoryWithArticlesAndUnknownAccountIsBlockingOnce()
    {
        var data = Fixtures.Data(
            categories: [Fixtures.Category(10, account: 4002)],
            articles: [Fixtures.Article(1, category: 10), Fixtures.Article(2, category: 10)]);

        var finding = Assert.Single(WithCode(Run(data), "categoryUnknownAccount"));
        Assert.Equal(new[] { 10 }, finding.OldIds);
        Assert.Equal("4002", finding.Value);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
    }

    [Fact]
    public void CategoryWithArticlesAndAccountWithoutTaxRateIsBlockingNamingTheTaxRate()
    {
        var data = Fixtures.Data(
            accounts: [new LegacyAccount(4000, null)],
            categories: [Fixtures.Category(10, account: 4000)],
            articles: [Fixtures.Article(1, category: 10)]);

        var finding = Assert.Single(WithCode(Run(data), "categoryUnknownAccount"));
        Assert.Equal(new[] { 10 }, finding.OldIds);
        Assert.Equal("Kategorie", finding.Name);
        Assert.Equal("4000", finding.Value);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
        Assert.Contains("Steuersatz", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CategoryWithArticlesAndAccountWithUnknownTaxRateIsBlocking()
    {
        var data = Fixtures.Data(
            accounts: [new LegacyAccount(4000, 99)],
            categories: [Fixtures.Category(10, account: 4000)],
            articles: [Fixtures.Article(1, category: 10)]);

        var finding = Assert.Single(WithCode(Run(data), "categoryUnknownAccount"));
        Assert.Equal(new[] { 10 }, finding.OldIds);
        Assert.Equal("4000", finding.Value);
        Assert.Contains("Steuersatz", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CategoryWithoutArticlesAndAccountWithoutTaxRateHasNoFinding()
    {
        var data = Fixtures.Data(
            accounts: [new LegacyAccount(4000, 1), new LegacyAccount(4002, null)],
            categories: [Fixtures.Category(10), Fixtures.Category(11, account: 4002)],
            articles: [Fixtures.Article(1, category: 10)]);

        Assert.Empty(WithCode(Run(data), "categoryUnknownAccount"));
    }

    [Fact]
    public void ParentOfACategoryWithArticlesIsCheckedForItsAccountTaxRateAndName()
    {
        var data = Fixtures.Data(
            accounts: [new LegacyAccount(4000, 1), new LegacyAccount(4002, null)],
            categories: [Fixtures.Category(12, name: "   ", account: 4002), Fixtures.Category(11, parent: 12, name: "Unter")],
            articles: [Fixtures.Article(1, category: 11)]);

        var findings = Run(data);

        Assert.Equal(new[] { 12 }, WithCode(findings, "categoryUnknownAccount").Single().OldIds);
        Assert.Equal(new[] { 12 }, WithCode(findings, "categoryNoName").Single().OldIds);
    }

    [Fact]
    public void CategoryWithArticlesAndNoNameAfterCleaningIsBlockingWithOldIdAndAccount()
    {
        var data = Fixtures.Data(
            categories: [Fixtures.Category(10, name: "\u0001  ", account: 4000)],
            articles: [Fixtures.Article(1, category: 10)]);

        var finding = Assert.Single(WithCode(Run(data), "categoryNoName"));
        Assert.Equal(new[] { 10 }, finding.OldIds);
        Assert.Equal("4000", finding.Value);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
    }

    [Fact]
    public void CategoryWithoutArticlesAndNoNameHasNoFinding()
    {
        var data = Fixtures.Data(
            categories: [Fixtures.Category(10), Fixtures.Category(11, name: "")],
            articles: [Fixtures.Article(1, category: 10)]);

        Assert.Empty(WithCode(Run(data), "categoryNoName"));
    }

    [Fact]
    public void CategoryWithoutArticlesAndUnknownAccountHasNoFinding()
    {
        var data = Fixtures.Data(
            categories: [Fixtures.Category(10), Fixtures.Category(11, account: 4002)],
            articles: [Fixtures.Article(1, category: 10)]);

        Assert.Empty(WithCode(Run(data), "categoryUnknownAccount"));
    }

    [Fact]
    public void MissingVendorFactorIsOutOfRangeAndBlocking()
    {
        var data = Fixtures.Data(
            vendors: [Fixtures.Vendor(1, factor: null)],
            articles: [Fixtures.Article(1)]);

        var finding = Assert.Single(WithCode(Run(data), "valueOutOfRange"));
        Assert.Equal(new[] { 1 }, finding.OldIds);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
    }

    [Theory]
    [InlineData(0.99)]
    [InlineData(10.00)]
    public void VendorFactorOutsideOneToNineNinetyNineIsBlocking(double factor)
    {
        var data = Fixtures.Data(
            vendors: [Fixtures.Vendor(1, factor: (decimal)factor)],
            articles: [Fixtures.Article(1)]);

        var finding = Assert.Single(WithCode(Run(data), "valueOutOfRange"));
        Assert.Equal(new[] { 1 }, finding.OldIds);
        Assert.Equal(FindingSeverity.Blocking, finding.Severity);
    }

    [Fact]
    public void VendorFactorAtTheBoundsIsAccepted()
    {
        var data = Fixtures.Data(
            vendors: [Fixtures.Vendor(1, factor: 1.00m), Fixtures.Vendor(2, "Anders", 9.99m)],
            articles: [Fixtures.Article(1, vendor: 1), Fixtures.Article(2, vendor: 2)]);

        Assert.Empty(WithCode(Run(data), "valueOutOfRange"));
    }

    [Fact]
    public void PriceAboveLimitIsOutOfRangeForBuyingAndSellingPrice()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(1, buy: 100000m, sell: 100000m), Fixtures.Article(2, sell: 99999.99m)]);

        var found = WithCode(Run(data), "valueOutOfRange");
        Assert.Equal(new[] { 1, 1 }, found.Select(finding => finding.OldIds.Single()));
        Assert.All(found, finding => Assert.Equal(FindingSeverity.Blocking, finding.Severity));
    }

    [Fact]
    public void NameLongerThanTwoHundredAfterCleaningIsOutOfRange()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(1, name: new string('x', 201))]);

        var finding = Assert.Single(WithCode(Run(data), "valueOutOfRange"));
        Assert.Equal(new[] { 1 }, finding.OldIds);
    }

    [Fact]
    public void NameOfExactlyTwoHundredAfterTrimmingIsAccepted()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(1, name: "  " + new string('x', 200) + "  ")]);

        Assert.Empty(Run(data).All);
    }

    [Fact]
    public void ManufacturerNumberLongerThanFiftyIsOutOfRange()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(1, manufacturerNumber: new string('9', 51))]);

        var finding = Assert.Single(WithCode(Run(data), "valueOutOfRange"));
        Assert.Equal(new[] { 1 }, finding.OldIds);
    }

    [Fact]
    public void ArticleWithTwoProblemsYieldsTwoFindings()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(5, name: "Doppelt", vendor: null, sell: 0m)]);

        var findings = Run(data);

        Assert.Equal(new[] { "articleNoSellingPrice", "articleNoVendor" }, findings.All.Select(finding => finding.Code).OrderBy(code => code, StringComparer.Ordinal));
        Assert.Contains(findings.All, finding => finding.Code == "articleNoVendor" && finding.OldIds.SequenceEqual(new[] { 5 }));
        Assert.Contains(findings.All, finding => finding.Code == "articleNoSellingPrice" && finding.OldIds.SequenceEqual(new[] { 5 }));
    }

    [Fact]
    public void FindingListsOldIdNameAndEan()
    {
        var data = Fixtures.Data(articles: [Fixtures.Article(7, name: "Dekoherz", ean: "4037846136569", sell: 0m)]);

        var finding = Assert.Single(WithCode(Run(data), "articleNoSellingPrice"));
        Assert.Equal(new[] { 7 }, finding.OldIds);
        Assert.Equal("Dekoherz", finding.Name);
        Assert.Equal("4037846136569", finding.Value);
    }
}
