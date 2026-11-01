using System.Text.Json;
using Kilian.Api.Stock;

namespace Kilian.Api.UnitTests.Stock;

public sealed class QuantityTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Theory]
    [InlineData("15", 15)]
    [InlineData("2.5", 2.5)]
    [InlineData("0.001", 0.001)]
    [InlineData("99999.999", 99999.999)]
    public void Parse_AcceptsJsonNumbersWithinLimits(string json, decimal expected)
    {
        var result = Quantity.Parse(Json(json), QuantityRule.Positive);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void Parse_MoreThanThreeDecimals_IsTooManyDecimals()
    {
        var result = Quantity.Parse(Json("1.2345"), QuantityRule.Positive);

        Assert.Equal("tooManyDecimals", result.Error);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData("100000")]
    [InlineData("-100000")]
    [InlineData("99999.9995")]
    public void Parse_AbsoluteValueAboveLimit_IsOutOfRange(string json)
    {
        var result = Quantity.Parse(Json(json), QuantityRule.NonZero);

        Assert.Contains(result.Error, new[] { "outOfRange", "tooManyDecimals" });
        Assert.Null(result.Value);
    }

    [Fact]
    public void Parse_NotANumber_IsInvalidNumber()
    {
        Assert.Equal("invalidNumber", Quantity.Parse(Json("\"2\""), QuantityRule.Positive).Error);
        Assert.Equal("invalidNumber", Quantity.Parse(Json("true"), QuantityRule.NonNegative).Error);
    }

    [Fact]
    public void Parse_Transfer_CountMustBePositive()
    {
        Assert.Equal("notPositive", Quantity.Parse(Json("0"), QuantityRule.Positive).Error);
        Assert.Equal("notPositive", Quantity.Parse(Json("-1"), QuantityRule.Positive).Error);
    }

    [Fact]
    public void Parse_Delivery_CountMayBeZero_NegativeIsNotAllowed()
    {
        var zero = Quantity.Parse(Json("0"), QuantityRule.NonNegative);

        Assert.Null(zero.Error);
        Assert.Equal(0m, zero.Value);
        Assert.Equal("notPositive", Quantity.Parse(Json("-0.5"), QuantityRule.NonNegative).Error);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("-3")]
    [InlineData("-2.5")]
    public void Parse_Correction_AnyNonZeroSignedChangeIsAccepted(string json)
    {
        var result = Quantity.Parse(Json(json), QuantityRule.NonZero);

        Assert.Null(result.Error);
        Assert.Equal(decimal.Parse(json, System.Globalization.CultureInfo.InvariantCulture), result.Value);
    }

    [Fact]
    public void Parse_Correction_ZeroChangeIsRefused()
    {
        Assert.Equal("zero", Quantity.Parse(Json("0"), QuantityRule.NonZero).Error);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("-2.5", -2.5)]
    [InlineData("3", 3)]
    public void Parse_CorrectionDraft_AnySignedValueIsHeld(string json, decimal expected)
    {
        var result = Quantity.Parse(Json(json), QuantityRule.Signed);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData("2.5", true)]
    [InlineData("0.001", true)]
    [InlineData("3.000", false)]
    [InlineData("3", false)]
    public void HasDecimals_IsTrueOnlyForAFractionalPart(string json, bool expected)
    {
        var value = Quantity.Parse(Json(json), QuantityRule.NonZero).Value
            ?? decimal.Parse(json, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, Quantity.HasDecimals(value));
    }

    [Fact]
    public void HasDecimals_OfLiteralValues()
    {
        Assert.True(Quantity.HasDecimals(2.5m));
        Assert.False(Quantity.HasDecimals(3.000m));
    }
}
