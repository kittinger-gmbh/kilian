using Kilian.Api.Articles;
using Kilian.Api.Inventory;

namespace Kilian.Api.UnitTests.Inventory;

/// <summary>The valuation rules of the count (research R6): the default valuation of an article, the adjusted flag of an entry and
/// when a change of the default revalues the open runs.</summary>
public sealed class ValuationTests
{
    private static Article Article(decimal buyingPrice, decimal? valuation) => new() { BuyingPrice = buyingPrice, Valuation = valuation };

    // ------------------------------------------------------------------ DefaultFor

    [Fact]
    public void DefaultFor_WithAValuation_IsTheValuation()
    {
        var (value, basis) = Valuation.DefaultFor(Article(buyingPrice: 3.98m, valuation: 2.5m));

        Assert.Equal(2.5m, value);
        Assert.Equal(ValueBasis.Valuation, basis);
    }

    [Fact]
    public void DefaultFor_WithoutAValuation_IsTheBuyingPrice()
    {
        var (value, basis) = Valuation.DefaultFor(Article(buyingPrice: 3.98m, valuation: null));

        Assert.Equal(3.98m, value);
        Assert.Equal(ValueBasis.BuyingPrice, basis);
    }

    [Fact]
    public void DefaultFor_ZeroValuation_IsStillAValuation()
    {
        var (value, basis) = Valuation.DefaultFor(Article(buyingPrice: 3.98m, valuation: 0m));

        Assert.Equal(0m, value);
        Assert.Equal(ValueBasis.Valuation, basis);
    }

    // ------------------------------------------------------------------ IsAdjusted

    [Fact]
    public void IsAdjusted_EnteredOtherThanDefault_WithoutRemembering_IsTrue()
    {
        Assert.True(Valuation.IsAdjusted(entered: 1.5m, defaultValue: 2m, rememberValuation: false));
    }

    [Fact]
    public void IsAdjusted_EnteredEqualToDefault_IsFalse()
    {
        Assert.False(Valuation.IsAdjusted(entered: 2m, defaultValue: 2m, rememberValuation: false));
    }

    [Fact]
    public void IsAdjusted_EnteredOtherThanDefault_WithRemembering_IsFalse()
    {
        Assert.False(Valuation.IsAdjusted(entered: 1.5m, defaultValue: 2m, rememberValuation: true));
    }

    [Fact]
    public void IsAdjusted_EditBackToTheDefault_ClearsTheFlag()
    {
        // The flag of an entry follows its value: adjusted while different, cleared once the value is the default again.
        var adjusted = Valuation.IsAdjusted(entered: 1m, defaultValue: 2m, rememberValuation: false);
        var backToDefault = Valuation.IsAdjusted(entered: 2m, defaultValue: 2m, rememberValuation: false);

        Assert.True(adjusted);
        Assert.False(backToDefault);
    }

    [Fact]
    public void IsAdjusted_ComparesDecimalsByValue_NotByScale()
    {
        Assert.False(Valuation.IsAdjusted(entered: 2.50m, defaultValue: 2.5m, rememberValuation: false));
    }

    // ------------------------------------------------------------------ DefaultChanged

    [Fact]
    public void DefaultChanged_WhenTheValuationChanges_IsTrue()
    {
        Assert.True(Valuation.DefaultChanged(Article(3.98m, 2m), Article(3.98m, 2.5m)));
    }

    [Fact]
    public void DefaultChanged_WhenTheValuationIsSet_IsTrue()
    {
        Assert.True(Valuation.DefaultChanged(Article(3.98m, null), Article(3.98m, 2.5m)));
    }

    [Fact]
    public void DefaultChanged_WhenTheValuationIsRemoved_IsTrue()
    {
        Assert.True(Valuation.DefaultChanged(Article(3.98m, 2.5m), Article(3.98m, null)));
    }

    [Fact]
    public void DefaultChanged_WhenTheBuyingPriceChangesWhileTheValuationIsNull_IsTrue()
    {
        Assert.True(Valuation.DefaultChanged(Article(3.98m, null), Article(4.50m, null)));
    }

    [Fact]
    public void DefaultChanged_WhenTheBuyingPriceChangesWhileAValuationIsStored_IsFalse()
    {
        Assert.False(Valuation.DefaultChanged(Article(3.98m, 2.5m), Article(4.50m, 2.5m)));
    }

    [Fact]
    public void DefaultChanged_WhenNothingChanges_IsFalse()
    {
        Assert.False(Valuation.DefaultChanged(Article(3.98m, null), Article(3.98m, null)));
        Assert.False(Valuation.DefaultChanged(Article(3.98m, 2.5m), Article(3.98m, 2.5m)));
    }
}
