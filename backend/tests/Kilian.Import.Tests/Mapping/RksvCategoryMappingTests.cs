using Kilian.Api.TaxRates;
using Kilian.Import.Target;

namespace Kilian.Import.Tests.Mapping;

/// <summary>Imported tax rates get the RKSV rate category of feature 012 (research R16), as the Fiscalization migration maps them.</summary>
public sealed class RksvCategoryMappingTests
{
    [Theory]
    [InlineData(20, RksvCategory.Normal)]
    [InlineData(10, RksvCategory.Reduced1)]
    [InlineData(13, RksvCategory.Reduced2)]
    [InlineData(0, RksvCategory.Zero)]
    public void Austrian_rates_get_their_category(int percentage, RksvCategory expected) =>
        Assert.Equal(expected, MasterDataWriter.RksvCategoryOf(percentage));

    [Theory]
    [InlineData(5)]
    [InlineData(19)]
    public void Other_rates_get_none(int percentage) =>
        Assert.Null(MasterDataWriter.RksvCategoryOf(percentage));
}
