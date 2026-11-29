using Kilian.Api.SumUp;

namespace Kilian.Api.UnitTests.SumUp;

/// <summary>Euro amounts in KILIAN to SumUp minor units and back (T007, research R2, contracts/sumup.md).</summary>
public sealed class MinorUnitsTests
{
    [Fact]
    public void ToCents_TwoDecimals_IsTheCentValue() => Assert.Equal(4730L, MinorUnits.ToCents(47.30m));

    [Fact]
    public void ToCents_OneCent_IsOne() => Assert.Equal(1L, MinorUnits.ToCents(0.01m));

    [Fact]
    public void ToCents_WholeEuros_AreHundredsOfCents() => Assert.Equal(1000L, MinorUnits.ToCents(10m));

    [Fact]
    public void ToCents_MoreThanTwoDecimals_IsRefused() =>
        Assert.Throws<ArgumentException>(() => MinorUnits.ToCents(1.234m));

    [Fact]
    public void ToCents_ZeroIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MinorUnits.ToCents(0m));

    [Fact]
    public void ToCents_NegativeIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MinorUnits.ToCents(-1m));

    [Fact]
    public void FromSumUp_MinorUnitsTwo_DividesByOneHundred() =>
        Assert.Equal(47.30m, MinorUnits.FromSumUp(4730, 2));

    [Fact]
    public void FromSumUp_DecimalWithTwoPlaces_IsKeptAsIs() =>
        Assert.Equal(47.30m, MinorUnits.FromSumUp(47.30m));

    [Fact]
    public void FromSumUp_DecimalWithMoreThanTwoPlaces_IsRefused() =>
        Assert.Throws<ArgumentException>(() => MinorUnits.FromSumUp(47.345m));

    [Fact]
    public void FromSumUp_OtherMinorUnitsAreRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MinorUnits.FromSumUp(4730, 3));
}
