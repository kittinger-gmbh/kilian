using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Tests.Support;
using static Kilian.Import.Checks.Checks;

namespace Kilian.Import.Tests.Mapping;

/// <summary>
/// Nothing is dropped silently: when the checks leave no blocking finding, every article group ends up in the plan (data-model
/// "Checks", research R7).
/// </summary>
public sealed class MasterDataPlanTests
{
    /// <summary>The checks, the merges and the plan in the order of the run; the plan is null when a blocking finding exists.</summary>
    private static (Findings Findings, MasterDataPlan? Plan, IReadOnlyList<ArticleGroup> Groups) Run(LegacyData data)
    {
        var findings = new Findings();
        RunArticleChecks(data, findings);
        RunTextChecks(data, findings);
        var vendors = VendorMerge.Merge(data.Vendors, data.Articles, findings);
        var groups = ArticleMerge.Merge(data.Articles, vendors, findings);
        EanChecks.Run(data.Articles, ArticleMerge.GroupOfArticle(groups), findings);
        if (findings.HasBlocking)
        {
            return (findings, null, groups);
        }

        var resolved = VendorMerge.Resolve(vendors, [], null, findings);
        return (findings, MasterDataPlan.Build(data, resolved, groups, [], findings), groups);
    }

    /// <summary>Two tax rates with the same percentage, a vendor name twice, a merged manufacturer number and an unused category.</summary>
    private static LegacyData Scenario() => Fixtures.Data(
        taxRates: [new LegacyTaxRate(1, 20), new LegacyTaxRate(2, 10), new LegacyTaxRate(3, 20)],
        accounts: [new LegacyAccount(4000, 1), new LegacyAccount(4001, 2), new LegacyAccount(4002, null)],
        vendors: [Fixtures.Vendor(1, "Schaut"), Fixtures.Vendor(2, "schaut"), Fixtures.Vendor(3, "Mayer", 2.0m), Fixtures.Vendor(4, "Leer")],
        categories:
        [
            Fixtures.Category(10, name: "Schuhe", account: 4000),
            Fixtures.Category(11, parent: 10, name: "Herren", account: 4000),
            Fixtures.Category(12, name: "Taschen", account: 4001),
            Fixtures.Category(13, name: "Ungenutzt", account: 4002),
        ],
        articles:
        [
            Fixtures.Article(1, "Sneaker", vendor: 1, category: 11, buy: 40m, sell: 79.90m, ean: "4012345678901", manufacturerNumber: "A-1",
                created: new DateTime(2020, 1, 1)),
            Fixtures.Article(2, "Sneaker neu", vendor: 2, category: 11, buy: 42m, sell: 80m, ean: "4012345678024", manufacturerNumber: "a-1",
                created: new DateTime(2021, 1, 1)),
            Fixtures.Article(3, "Tasche", vendor: 3, category: 12, buy: null, sell: 49.90m),
        ]);

    [Fact]
    public void WhenNoBlockingFindingExistsEveryArticleGroupEndsInThePlan()
    {
        var data = Scenario();

        var (findings, plan, groups) = Run(data);

        Assert.False(findings.HasBlocking);
        Assert.NotNull(plan);
        Assert.Equal(groups.Count, plan.Articles.Count);
        Assert.Equal(2, groups.Count);
        foreach (var article in data.Articles)
        {
            Assert.True(plan.ArticleIdByOldId.ContainsKey(article.OldId), $"Artikel {article.OldId} fehlt im Plan.");
        }

        Assert.Equal(new[] { 10, 11, 12 }, plan.CategoryIdByOldId.Keys.Order());
        Assert.Equal(2, plan.Vendors.Count);
        Assert.Equal(2, plan.TaxRates.Count);
        Assert.Equal(new[] { 4000, 4001 }, plan.Accounts.Select(account => account.AccountNumber).Order());
    }

    [Fact]
    public void AccountWithoutTaxRateUsedByAnArticleCategoryBlocksInsteadOfDroppingTheArticles()
    {
        var data = Scenario() with
        {
            Accounts = [new LegacyAccount(4000, null), new LegacyAccount(4001, 2), new LegacyAccount(4002, null)],
        };

        var (findings, plan, _) = Run(data);

        Assert.True(findings.HasBlocking);
        Assert.Null(plan);
        Assert.Contains(findings.All, finding => finding.Code == "categoryUnknownAccount" && finding.OldIds.SequenceEqual(new[] { 11 }));
    }
}
