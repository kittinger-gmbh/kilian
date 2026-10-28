using System.Globalization;
using Kilian.Api.Vendors;

namespace Kilian.Api.UnitTests.Vendors;

// Assumed API (implemented by T030):
//   public sealed record VendorInput(string? Name, decimal? CalculationFactor)
//   string? VendorInput.TrimmedName                       -> Name with leading/trailing white space removed (null stays null)
//   IReadOnlyDictionary<string, string[]> VendorInput.Validate()
//                                                         -> field -> error codes; empty when valid. Validates TrimmedName.
//                                                            At most one code per field, precedence:
//                                                            name: required > tooLong > invalidCharacters
//                                                            calculationFactor: required > outOfRange > tooManyDecimals
//   Field names: "name", "calculationFactor". Codes as in data-model.md.
public sealed class VendorInputTests
{
    private static decimal Factor(string text) => decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);

    [Fact]
    public void TrimmedName_RemovesLeadingAndTrailingWhiteSpace()
    {
        var input = new VendorInput("  Dekowelt GmbH \t", 2.5m);

        Assert.Equal("Dekowelt GmbH", input.TrimmedName);
        Assert.Empty(input.Validate());
    }

    [Fact]
    public void Validate_ValidInput_ReturnsNoErrors()
    {
        var errors = new VendorInput("  Dekowelt GmbH ", 2.5m).Validate();

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n ")]
    public void Validate_MissingOrBlankName_IsRequired(string? name)
    {
        var errors = new VendorInput(name, 2.5m).Validate();

        Assert.Equal(["required"], errors["name"]);
    }

    [Fact]
    public void Validate_NameOf100Characters_IsAccepted()
    {
        var name = new string('A', 100);

        Assert.Empty(new VendorInput(name, 2.5m).Validate());
    }

    [Fact]
    public void Validate_NameOf101Characters_IsTooLong()
    {
        var name = new string('A', 101);

        var errors = new VendorInput(name, 2.5m).Validate();

        Assert.Equal(["tooLong"], errors["name"]);
    }

    [Fact]
    public void Validate_LengthIsCheckedAfterTrimming()
    {
        var name = "  " + new string('A', 100) + "  ";

        Assert.Empty(new VendorInput(name, 2.5m).Validate());
    }

    [Theory]
    [InlineData("Dekowelt\u0000GmbH")]
    [InlineData("Dekowelt\u0001GmbH")]
    [InlineData("Dekowelt\u001FGmbH")]
    [InlineData("Dekowelt\u007FGmbH")]
    public void Validate_ControlCharacters_AreInvalid(string name)
    {
        var errors = new VendorInput(name, 2.5m).Validate();

        Assert.Equal(["invalidCharacters"], errors["name"]);
    }

    [Theory]
    [InlineData("Müller & Söhne")]
    [InlineData("Dekowelt GmbH")]
    public void Validate_NormalCharacters_AreAccepted(string name)
    {
        Assert.Empty(new VendorInput(name, 2.5m).Validate());
    }

    [Theory]
    [InlineData("1.00")]
    [InlineData("1.0")]
    [InlineData("2.5")]
    [InlineData("9.99")]
    public void Validate_FactorsInRangeWithAtMostTwoDecimals_AreAccepted(string factor)
    {
        Assert.Empty(new VendorInput("Dekowelt GmbH", Factor(factor)).Validate());
    }

    [Fact]
    public void Validate_MissingFactor_IsRequired()
    {
        var errors = new VendorInput("Dekowelt GmbH", null).Validate();

        Assert.Equal(["required"], errors["calculationFactor"]);
    }

    [Theory]
    [InlineData("0.8")]
    [InlineData("0.99")]
    [InlineData("10")]
    [InlineData("25")]
    [InlineData("9.991")]
    public void Validate_FactorOutsideRange_IsOutOfRange(string factor)
    {
        var errors = new VendorInput("Dekowelt GmbH", Factor(factor)).Validate();

        Assert.Equal(["outOfRange"], errors["calculationFactor"]);
    }

    [Fact]
    public void Validate_FactorWithThreeDecimals_IsTooManyDecimals()
    {
        var errors = new VendorInput("Dekowelt GmbH", Factor("2.555")).Validate();

        Assert.Equal(["tooManyDecimals"], errors["calculationFactor"]);
    }

    [Fact]
    public void Validate_AllErrorsOfARequestAreReturnedTogether()
    {
        var errors = new VendorInput("   ", Factor("25")).Validate();

        Assert.Equal(["required"], errors["name"]);
        Assert.Equal(["outOfRange"], errors["calculationFactor"]);
        Assert.Equal(2, errors.Count);
    }
}
