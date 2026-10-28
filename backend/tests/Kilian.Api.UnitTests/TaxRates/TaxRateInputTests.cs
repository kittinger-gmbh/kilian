using System.Globalization;
using System.Text.Json;
using Kilian.Api.TaxRates;

namespace Kilian.Api.UnitTests.TaxRates;

// Assumed API (implemented by T036):
//   public sealed record TaxRateInput(decimal? Percentage)
//   static TaxRateInput TaxRateInput.From(JsonElement root)   -> reads "percentage" leniently (missing, null, string or boolean = null)
//   IReadOnlyDictionary<string, string[]> TaxRateInput.Validate()
//                                                            -> field "percentage" -> one code, precedence required > outOfRange > tooManyDecimals
public sealed class TaxRateInputTests
{
    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static TaxRateInput Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return TaxRateInput.From(document.RootElement);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"percentage\":null}")]
    [InlineData("{\"percentage\":\"20\"}")]
    [InlineData("{\"percentage\":true}")]
    [InlineData("{\"percentage\":false}")]
    public void Validate_MissingNullStringOrBoolean_IsRequired(string json)
    {
        var errors = Parse(json).Validate();

        Assert.Equal(["required"], errors["percentage"]);
        Assert.Single(errors);
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("-1")]
    [InlineData("100.01")]
    [InlineData("101")]
    public void Validate_OutsideZeroToHundred_IsOutOfRange(string text)
    {
        var errors = new TaxRateInput(Number(text)).Validate();

        Assert.Equal(["outOfRange"], errors["percentage"]);
    }

    [Fact]
    public void Validate_NumberBeyondDecimalRange_IsOutOfRange()
    {
        var errors = Parse("{\"percentage\":1e40}").Validate();

        Assert.Equal(["outOfRange"], errors["percentage"]);
    }

    [Theory]
    [InlineData("7.555")]
    [InlineData("0.001")]
    [InlineData("20.005")]
    public void Validate_MoreThanTwoDecimals_IsTooManyDecimals(string text)
    {
        var errors = new TaxRateInput(Number(text)).Validate();

        Assert.Equal(["tooManyDecimals"], errors["percentage"]);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("7.5")]
    [InlineData("20.00")]
    [InlineData("0.01")]
    [InlineData("99.99")]
    public void Validate_ValidPercentage_ReturnsNoErrors(string text)
    {
        var errors = new TaxRateInput(Number(text)).Validate();

        Assert.Empty(errors);
    }

    [Fact]
    public void From_Twenty_WithTwoDecimals_IsTheSameValueAsTwenty()
    {
        Assert.Equal(Parse("{\"percentage\":20}").Percentage, Parse("{\"percentage\":20.00}").Percentage);
    }
}
