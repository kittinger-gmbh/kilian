using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Mapping;

/// <summary>A missing or zero buying price is taken from the newest stocktake, else derived from the selling price (research R13).</summary>
public sealed class BuyingPriceTests
{
    private static ArticleGroup Single(LegacyArticle article) => new(article, [article], [], 1);

    [Fact]
    public void PositiveBuyingPriceIsKeptWithoutWarning()
    {
        var findings = new Findings();

        var result = BuyingPrice.Derive(Single(Fixtures.Article(1, buy: 3.5m)), [], 2.5m, findings);

        Assert.Equal(3.5m, result.Price);
        Assert.Null(result.Source);
        Assert.Empty(findings.All);
    }

    [Fact]
    public void MissingBuyingPriceUsesTheNewestStocktakeOfTheGroup()
    {
        var older = Fixtures.Article(1, buy: null, created: new DateTime(2019, 1, 1));
        var survivor = Fixtures.Article(2, buy: null, created: new DateTime(2021, 1, 1));
        var group = new ArticleGroup(survivor, [older, survivor], [], 1);
        var stocktake = new[]
        {
            Fixtures.Stocktake(1, 4m, new DateTime(2021, 6, 1)),
            Fixtures.Stocktake(2, 5m, new DateTime(2023, 3, 1)),
            Fixtures.Stocktake(99, 9m, new DateTime(2024, 1, 1)),
        };
        var findings = new Findings();

        var result = BuyingPrice.Derive(group, stocktake, 2.5m, findings);

        Assert.Equal(5m, result.Price);
        Assert.Equal("Inventur 2023", result.Source);
        var warning = Assert.Single(findings.All);
        Assert.Equal("buyingPriceDerived", warning.Code);
        Assert.Equal(FindingSeverity.Warning, warning.Severity);
        Assert.Contains("Inventur 2023", warning.Message);
    }

    [Fact]
    public void ZeroBuyingPriceIsTreatedLikeMissing()
    {
        var findings = new Findings();

        var result = BuyingPrice.Derive(Single(Fixtures.Article(1, buy: 0m, sell: 10m)), [], 2.5m, findings);

        Assert.Equal(4m, result.Price);
        Assert.Equal("aus Verkaufspreis", result.Source);
        Assert.Equal("buyingPriceDerived", Assert.Single(findings.All).Code);
    }

    [Fact]
    public void WithoutStocktakeTheBuyingPriceIsDerivedFromTheSellingPrice()
    {
        var findings = new Findings();

        var result = BuyingPrice.Derive(Single(Fixtures.Article(1, buy: null, sell: 10m)), [], 2.5m, findings);

        Assert.Equal(4m, result.Price);
        Assert.Equal("aus Verkaufspreis", result.Source);
        var warning = Assert.Single(findings.All);
        Assert.Equal("buyingPriceDerived", warning.Code);
        Assert.Equal(new[] { 1 }, warning.OldIds);
        Assert.Contains("aus Verkaufspreis", warning.Message);
    }

    [Fact]
    public void DerivedPriceRoundsHalfAwayFromZero()
    {
        var result = BuyingPrice.Derive(Single(Fixtures.Article(1, buy: null, sell: 0.05m)), [], 2m, new Findings());

        Assert.Equal(0.03m, result.Price);
    }

    [Fact]
    public void DerivedPriceIsAtLeastOneCent()
    {
        var result = BuyingPrice.Derive(Single(Fixtures.Article(1, buy: null, sell: 0.01m)), [], 9.99m, new Findings());

        Assert.Equal(0.01m, result.Price);
    }

    [Fact]
    public void DerivedPriceUsesTheFactorOfTheMergedVendor()
    {
        var result = BuyingPrice.Derive(Single(Fixtures.Article(1, buy: null, sell: 10m)), [], 3m, new Findings());

        Assert.Equal(3.33m, result.Price);
    }

    [Fact]
    public void StocktakeRowsOfOtherArticlesAreNotUsed()
    {
        var result = BuyingPrice.Derive(
            Single(Fixtures.Article(1, buy: null, sell: 10m)),
            [Fixtures.Stocktake(2, 7m, new DateTime(2023, 1, 1))],
            2.5m,
            new Findings());

        Assert.Equal("aus Verkaufspreis", result.Source);
        Assert.Equal(4m, result.Price);
    }
}
