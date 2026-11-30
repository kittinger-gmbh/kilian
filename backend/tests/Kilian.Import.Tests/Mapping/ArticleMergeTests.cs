using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Mapping;

/// <summary>Articles with the same merged vendor and manufacturer number form one group; the newest survives (research R7).</summary>
public sealed class ArticleMergeTests
{
    private static VendorMergeResult Vendors(params LegacyVendor[] vendors) =>
        VendorMerge.Merge(vendors, [], new Findings());

    [Fact]
    public void ArticlesGroupByMergedVendorAndTrimmedManufacturerNumber()
    {
        var vendors = Vendors(Fixtures.Vendor(1, "Schaut"), Fixtures.Vendor(2, "schaut"), Fixtures.Vendor(3, "Anderer"));
        var articles = new[]
        {
            Fixtures.Article(1, vendor: 1, manufacturerNumber: "504978"),
            Fixtures.Article(2, vendor: 2, manufacturerNumber: " 504978 "),
            Fixtures.Article(3, vendor: 3, manufacturerNumber: "504978"),
            Fixtures.Article(4, vendor: 1, manufacturerNumber: "504978-B"),
        };

        var groups = ArticleMerge.Merge(articles, vendors, new Findings());

        Assert.Equal(new[] { 2, 3, 4 }, groups.Select(group => group.Survivor.OldId).OrderBy(id => id));
        var merged = groups.Single(group => group.Members.Any(member => member.OldId == 1));
        Assert.Equal(new[] { 1, 2 }, merged.Members.Select(member => member.OldId));
        Assert.Single(groups.Single(group => group.Members.Any(member => member.OldId == 3)).Members);
    }

    [Fact]
    public void ManufacturerNumberIgnoresCase()
    {
        var groups = ArticleMerge.Merge(
            [Fixtures.Article(1, manufacturerNumber: "abc-7"), Fixtures.Article(2, manufacturerNumber: "ABC-7")],
            Vendors(Fixtures.Vendor(1)),
            new Findings());

        Assert.Equal(new[] { 1, 2 }, Assert.Single(groups).Members.Select(member => member.OldId));
    }

    [Fact]
    public void NewestTimestampSurvivesAndTiesGoToTheHigherOldId()
    {
        var vendors = Vendors(Fixtures.Vendor(1));
        var newest = ArticleMerge.Merge(
            [
                Fixtures.Article(1, manufacturerNumber: "A", created: new DateTime(2019, 3, 1)),
                Fixtures.Article(2, manufacturerNumber: "A", created: new DateTime(2021, 5, 1)),
                Fixtures.Article(3, manufacturerNumber: "A", created: new DateTime(2021, 5, 1)),
            ],
            vendors,
            new Findings());

        Assert.Equal(3, Assert.Single(newest).Survivor.OldId);

        var tie = ArticleMerge.Merge(
            [
                Fixtures.Article(4, manufacturerNumber: "B", created: new DateTime(2022, 1, 1)),
                Fixtures.Article(5, manufacturerNumber: "B", created: new DateTime(2022, 1, 1)),
            ],
            vendors,
            new Findings());

        Assert.Equal(5, Assert.Single(tie).Survivor.OldId);
    }

    [Fact]
    public void SurvivorKeepsItsNameCategoryPricesAndManufacturerNumber()
    {
        var older = Fixtures.Article(1, "Alt", category: 10, buy: 1m, sell: 2m, manufacturerNumber: "abc-1", created: new DateTime(2019, 1, 1));
        var survivor = Fixtures.Article(2, "Neu", category: 11, buy: 3m, sell: 7m, manufacturerNumber: "ABC-1", created: new DateTime(2021, 1, 1));

        var group = Assert.Single(ArticleMerge.Merge([older, survivor], Vendors(Fixtures.Vendor(1)), new Findings()));

        Assert.Equal(2, group.Survivor.OldId);
        Assert.Equal("Neu", group.Survivor.Name);
        Assert.Equal(11, group.Survivor.CategoryOldId);
        Assert.Equal(3m, group.Survivor.BuyingPrice);
        Assert.Equal(7m, group.Survivor.SellingPrice);
        Assert.Equal("ABC-1", group.Survivor.ManufacturerNumber);
    }

    [Fact]
    public void EansAreTheDeduplicatedUnionOfTheGroup()
    {
        var groups = ArticleMerge.Merge(
            [
                Fixtures.Article(1, manufacturerNumber: "N", ean: "4037846136569"),
                Fixtures.Article(2, manufacturerNumber: "N", ean: "4037846136569"),
                Fixtures.Article(3, manufacturerNumber: "N", ean: "036000291452"),
                Fixtures.Article(4, manufacturerNumber: "N", ean: "060450"),
            ],
            Vendors(Fixtures.Vendor(1)),
            new Findings());

        var group = Assert.Single(groups);
        Assert.Equal(new[] { "4037846136569", "0036000291452" }, group.Eans);
    }

    [Fact]
    public void SharedManufacturerNumberWarnsWithEveryArticle()
    {
        var findings = new Findings();

        ArticleMerge.Merge(
            [Fixtures.Article(1, "Erste", manufacturerNumber: "504978"), Fixtures.Article(2, "Zweite", manufacturerNumber: "504978")],
            Vendors(Fixtures.Vendor(1)),
            findings);

        var warning = Assert.Single(findings.All, finding => finding.Code == "manufacturerNumberShared");
        Assert.Equal(FindingSeverity.Warning, warning.Severity);
        Assert.Equal(new[] { 1, 2 }, warning.OldIds);
        Assert.Contains("504978", warning.Message);
        Assert.Contains("Schaut", warning.Message);
        Assert.Contains("Erste", warning.Message);
        Assert.Contains("Zweite", warning.Message);
    }

    [Fact]
    public void MergedArticlesWarnWithOldIdsAndSurvivor()
    {
        var findings = new Findings();

        ArticleMerge.Merge(
            [Fixtures.Article(1, manufacturerNumber: "504978"), Fixtures.Article(2, manufacturerNumber: "504978")],
            Vendors(Fixtures.Vendor(1)),
            findings);

        var warning = Assert.Single(findings.All, finding => finding.Code == "articlesMerged");
        Assert.Equal(FindingSeverity.Warning, warning.Severity);
        Assert.Equal(new[] { 1, 2 }, warning.OldIds);
        Assert.Contains("→ 2", warning.Message);
    }

    [Fact]
    public void SingletonsAreGroupsOfOneWithoutWarnings()
    {
        var findings = new Findings();

        var groups = ArticleMerge.Merge(
            [Fixtures.Article(4, manufacturerNumber: "504978")],
            Vendors(Fixtures.Vendor(1)),
            findings);

        var group = Assert.Single(groups);
        Assert.Equal(4, group.Survivor.OldId);
        Assert.Single(group.Members);
        Assert.Empty(findings.All);
    }

    [Fact]
    public void EmptyManufacturerNumbersNeverGroup()
    {
        var findings = new Findings();

        var groups = ArticleMerge.Merge(
            [
                Fixtures.Article(1, manufacturerNumber: null),
                Fixtures.Article(2, manufacturerNumber: "   "),
                Fixtures.Article(3, manufacturerNumber: null),
            ],
            Vendors(Fixtures.Vendor(1)),
            findings);

        Assert.Equal(new[] { 1, 2, 3 }, groups.Select(group => group.Survivor.OldId));
        Assert.Empty(findings.All);
    }
}
