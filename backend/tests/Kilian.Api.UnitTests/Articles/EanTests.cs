using Kilian.Api.Articles;

namespace Kilian.Api.UnitTests.Articles;

// Shared EAN vectors (research R3). The frontend test frontend/tests/unit/articles/ean.test.ts (T036) copies this block verbatim.
//
//   input               result
//   "4006381333931"     valid "4006381333931"
//   "96385074"          valid "96385074"                 (EAN-8)
//   "036000291452"      valid "0036000291452"            (UPC-A, prefixed with 0)
//   "4006381333932"     invalidCheckDigit
//   "12345"             invalidLength
//   "40063813339A1"     invalidFormat
//   "4006-3813 33931"   valid "4006381333931"            (spaces and hyphens removed)
//
//   custom = 13 digits starting "2100000": "2100000000005" yes; "2100001000006" no; "21000000" no
//   BuildCustom(0)     "2100000000005"
//   BuildCustom(1)     "2100000000012"
//   BuildCustom(99999) "2100000999996"
//
// Assumed API (implemented by T039):
//   public static EanResult Ean.Normalise(string input)   -> Ean set and Error null when valid; Error = invalidFormat | invalidLength | invalidCheckDigit
//   public sealed record EanResult(string? Ean, string? Error)
//   public static bool Ean.IsCustom(string ean)           -> on a normalised EAN
//   public static string Ean.BuildCustom(int number)      -> number 0…99999, otherwise ArgumentOutOfRangeException
public sealed class EanTests
{
    [Theory]
    [InlineData("4006381333931", "4006381333931")]
    [InlineData("96385074", "96385074")]
    [InlineData("036000291452", "0036000291452")]
    [InlineData("4006-3813 33931", "4006381333931")]
    [InlineData(" 4006 381 333931 ", "4006381333931")]
    [InlineData("9-6-3-8-5-0-7-4", "96385074")]
    public void Normalise_ValidVectors_ReturnTheNormalisedEan(string input, string expected)
    {
        var result = Ean.Normalise(input);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Ean);
    }

    [Theory]
    [InlineData("4006381333932", "invalidCheckDigit")]
    [InlineData("96385075", "invalidCheckDigit")]
    [InlineData("036000291453", "invalidCheckDigit")]
    [InlineData("12345", "invalidLength")]
    [InlineData("", "invalidLength")]
    [InlineData("4006381333", "invalidLength")]
    [InlineData("40063813339310", "invalidLength")]
    [InlineData("40063813339A1", "invalidFormat")]
    [InlineData("4006381333931x", "invalidFormat")]
    [InlineData("4006.3813333931", "invalidFormat")]
    public void Normalise_InvalidVectors_ReturnTheErrorCodeAndNoEan(string input, string code)
    {
        var result = Ean.Normalise(input);

        Assert.Null(result.Ean);
        Assert.Equal(code, result.Error);
    }

    [Theory]
    [InlineData("2100000000005", true)]
    [InlineData("2100001000006", false)]
    [InlineData("2100000123456", true)]
    [InlineData("4006381333931", false)]
    [InlineData("21000000", false)]
    [InlineData("210000000000", false)]
    [InlineData("21000000000000", false)]
    public void IsCustom_TrueExactlyFor13DigitsStarting2100000(string ean, bool expected) =>
        Assert.Equal(expected, Ean.IsCustom(ean));

    [Theory]
    [InlineData(0, "2100000000005")]
    [InlineData(1, "2100000000012")]
    [InlineData(99999, "2100000999996")]
    public void BuildCustom_GivesThePrefixFiveDigitsAndTheCheckDigit(int number, string expected)
    {
        var ean = Ean.BuildCustom(number);

        Assert.Equal(expected, ean);
        Assert.Equal(ean, Ean.Normalise(ean).Ean);
        Assert.True(Ean.IsCustom(ean));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100000)]
    public void BuildCustom_OutsideZeroToNinetyNineThousandNineHundredNinetyNine_Throws(int number) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Ean.BuildCustom(number));
}
