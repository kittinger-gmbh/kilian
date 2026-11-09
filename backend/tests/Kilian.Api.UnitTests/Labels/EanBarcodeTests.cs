using Kilian.Api.Articles;
using Kilian.Api.Labels;

namespace Kilian.Api.UnitTests.Labels;

public sealed class EanBarcodeTests
{
    // GS1 reference for 4006381333931 (EAN-13). Digits 4 | 006381 | 333931: first digit 4 selects LGLLGG on the left.
    // Left codes L0 G0 L6 L3 G8 G1, right codes R3 R3 R3 R9 R3 R1 (check digit 1). 11 quiet + 95 bars + 7 quiet = 113 modules.
    private static readonly string Ean13Reference =
        new string('0', 11)
        + "101"
        + "0001101" + "0100111" + "0101111" + "0111101" + "0001001" + "0110011"
        + "01010"
        + "1000010" + "1000010" + "1000010" + "1110100" + "1000010" + "1100110"
        + "101"
        + new string('0', 7);

    // GS1 reference for 96385074 (EAN-8). Left codes L9 L6 L3 L8, right codes R5 R0 R7 R4 (check digit 4). 7 + 67 + 7 = 81 modules.
    private static readonly string Ean8Reference =
        new string('0', 7)
        + "101"
        + "0001011" + "0101111" + "0111101" + "0110111"
        + "01010"
        + "1001110" + "1110010" + "1000100" + "1011100"
        + "101"
        + new string('0', 7);

    [Fact]
    public void Encode_Ean13_MatchesTheGs1Reference()
    {
        var result = EanBarcode.Encode("4006381333931");

        Assert.Null(result.Error);
        Assert.Equal(113, result.Modules!.Length);
        Assert.Equal(Ean13Reference, result.Modules);
    }

    [Fact]
    public void Encode_Ean8_MatchesTheGs1Reference()
    {
        var result = EanBarcode.Encode("96385074");

        Assert.Null(result.Error);
        Assert.Equal(81, result.Modules!.Length);
        Assert.Equal(Ean8Reference, result.Modules);
    }

    [Fact]
    public void Encode_CustomEan_IsEncodedLikeAnyEan13()
    {
        var ean = Ean.BuildCustom(42);

        var result = EanBarcode.Encode(ean);

        Assert.Null(result.Error);
        Assert.Equal(113, result.Modules!.Length);
    }

    [Fact]
    public void Encode_CustomEanNumberOne_HasItsGs1CheckDigit()
    {
        // Custom EAN for sequence number 1: prefix 2100000, number 00001, check digit 2 (GS1 modulo 10).
        Assert.Null(EanBarcode.Encode("2100000000012").Error);
        Assert.Equal("invalidCheckDigit", EanBarcode.Encode("2100000000014").Error);
    }

    [Fact]
    public void Encode_UpcAWithLeadingZero_IsAnEan13()
    {
        // UPC-A 036000291452 is stored with a leading 0; the barcode is an EAN-13 of 13 digits.
        var result = EanBarcode.Encode("0036000291452");

        Assert.Null(result.Error);
        Assert.Equal(113, result.Modules!.Length);
    }

    [Fact]
    public void Encode_TwelveDigits_AreRefusedAsInvalidLength()
    {
        // The 12-digit UPC-A is normalised to 13 digits by Ean.Normalise before it reaches the barcode.
        Assert.Equal("invalidLength", EanBarcode.Encode("036000291452").Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234567")]
    [InlineData("123456789")]
    [InlineData("40063813339310")]
    public void Encode_WrongLength_IsInvalidLength(string digits)
    {
        var result = EanBarcode.Encode(digits);

        Assert.Equal("invalidLength", result.Error);
        Assert.Null(result.Modules);
    }

    [Theory]
    [InlineData("4006381333932")]
    [InlineData("96385075")]
    public void Encode_BadCheckDigit_IsInvalidCheckDigit(string digits)
    {
        var result = EanBarcode.Encode(digits);

        Assert.Equal("invalidCheckDigit", result.Error);
        Assert.Null(result.Modules);
    }

    [Fact]
    public void Encode_CustomEanWithWrongCheckDigit_IsInvalidCheckDigit()
    {
        var valid = Ean.BuildCustom(42);
        var last = valid[^1] - '0';
        var wrong = valid[..^1] + ((last + 1) % 10).ToString();

        Assert.Equal("invalidCheckDigit", EanBarcode.Encode(wrong).Error);
    }

    [Theory]
    [InlineData("40063813339X1")]
    [InlineData("4006 381333931")]
    public void Encode_NotOnlyDigits_IsInvalidFormat(string digits)
    {
        Assert.Equal("invalidFormat", EanBarcode.Encode(digits).Error);
    }

    [Fact]
    public void Group_SplitsEan13And8InTheUsualWay()
    {
        Assert.Equal("4 006381 333931", EanBarcode.Group("4006381333931"));
        Assert.Equal("9638 5074", EanBarcode.Group("96385074"));
    }
}
