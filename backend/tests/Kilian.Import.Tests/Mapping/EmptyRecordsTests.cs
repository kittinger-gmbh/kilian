using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Mapping;

/// <summary>Records without imported use are not imported and say so; emptiness is decided after merging (FR-007a).</summary>
public sealed class EmptyRecordsTests
{
    private static VendorMergeResult Vendors(LegacyData data) =>
        VendorMerge.Merge(data.Vendors, data.Articles, new Findings());

    private static (EmptyRecordsResult Result, IReadOnlyList<Finding> Notes) Run(LegacyData data)
    {
        var vendors = Vendors(data);
        var groups = ArticleMerge.Merge(data.Articles, vendors, new Findings());
        var findings = new Findings();

        var result = EmptyRecords.Find(data, vendors, groups, findings);

        return (result, findings.All.Where(finding => finding.Code == "notImportedEmpty").ToList());
    }

    [Fact]
    public void VendorWithoutArticlesIsNotImportedAndSaysSo()
    {
        var data = Fixtures.Data(
            vendors: [Fixtures.Vendor(1, "Schaut"), Fixtures.Vendor(2, "Leer")],
            articles: [Fixtures.Article(1, vendor: 1)]);

        var (_, notes) = Run(data);

        var note = Assert.Single(notes);
        Assert.Equal(FindingSeverity.Warning, note.Severity);
        Assert.Equal(new[] { 2 }, note.OldIds);
        Assert.Equal("Leer", note.Name);
    }

    [Fact]
    public void EmptinessIsDecidedAfterMerging()
    {
        var data = Fixtures.Data(
            vendors: [Fixtures.Vendor(1, "Schaut"), Fixtures.Vendor(2, "schaut")],
            articles: [Fixtures.Article(1, vendor: 2)]);

        var (result, notes) = Run(data);

        Assert.Empty(notes);
        Assert.Contains(1, result.VendorOldIds);
    }

    [Fact]
    public void CategoriesWithoutImportedUseAreNotImported()
    {
        var data = Fixtures.Data(
            categories:
            [
                Fixtures.Category(10, name: "Leer"),
                Fixtures.Category(12, name: "Oberkat"),
                Fixtures.Category(11, parent: 12, name: "Unterleer"),
                Fixtures.Category(13, name: "Gefüllt"),
            ],
            articles: [Fixtures.Article(1, category: 13)]);

        var (result, notes) = Run(data);

        Assert.Equal(new[] { "Leer", "Oberkat", "Unterleer" }, notes.Select(note => note.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Contains(13, result.CategoryOldIds);
        Assert.DoesNotContain(10, result.CategoryOldIds);
    }

    [Fact]
    public void TopLevelCategoryWithImportedSubCategoryIsImported()
    {
        var data = Fixtures.Data(
            categories: [Fixtures.Category(12, name: "Oberkat"), Fixtures.Category(11, parent: 12, name: "Unter")],
            articles: [Fixtures.Article(1, category: 11)]);

        var (result, notes) = Run(data);

        Assert.Empty(notes);
        Assert.Contains(12, result.CategoryOldIds);
        Assert.Contains(11, result.CategoryOldIds);
    }

    [Fact]
    public void AccountsAndTaxRatesWithoutImportedUseAreNotImported()
    {
        var data = Fixtures.Data(
            taxRates: [new LegacyTaxRate(1, 20), new LegacyTaxRate(2, 10), new LegacyTaxRate(3, 5)],
            accounts: [new LegacyAccount(4000, 1), new LegacyAccount(4002, 2)],
            categories: [Fixtures.Category(13, account: 4000), Fixtures.Category(14, account: 4002, name: "Ohne Artikel")],
            articles: [Fixtures.Article(1, category: 13)]);

        var (result, notes) = Run(data);

        Assert.Contains("Ohne Artikel", notes.Select(note => note.Name));
        Assert.Contains("4002", notes.Select(note => note.Value));
        Assert.Contains("10", notes.Select(note => note.Value));
        Assert.Contains("5", notes.Select(note => note.Value));
        Assert.DoesNotContain("20", notes.Select(note => note.Value));
        Assert.Contains(4000, result.AccountNumbers);
        Assert.DoesNotContain(4002, result.AccountNumbers);
        Assert.Equal(new[] { 1 }, result.TaxRateOldIds.OrderBy(id => id));
    }
}
