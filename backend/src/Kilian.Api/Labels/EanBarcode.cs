using System.Text;

namespace Kilian.Api.Labels;

/// <summary>
/// The module pattern of an EAN-13 or EAN-8 barcode with its quiet zones (research R4; GS1 General Specifications). A module is one
/// character: <c>1</c> is a bar, <c>0</c> a space. EAN-13 has 113 modules (11 quiet, 95 bars, 7 quiet), EAN-8 has 81 (7, 67, 7). Only
/// normalised EANs are encoded: 8 or 13 digits, with a correct check digit. Pure functions, no image.
/// </summary>
public static class EanBarcode
{
    /// <summary>Quiet zone left of an EAN-13 in modules.</summary>
    public const int Ean13LeftQuietZone = 11;

    /// <summary>Quiet zone right of an EAN-13 in modules.</summary>
    public const int Ean13RightQuietZone = 7;

    /// <summary>Quiet zone on each side of an EAN-8 in modules.</summary>
    public const int Ean8QuietZone = 7;

    private const string Guard = "101";
    private const string Centre = "01010";

    // Left-hand codes of the odd parity (set A, "L"), right-hand codes (set C, "R") and even parity (set B, "G").
    private static readonly string[] LeftOdd =
    [
        "0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011",
    ];

    private static readonly string[] LeftEven =
    [
        "0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111",
    ];

    private static readonly string[] Right =
    [
        "1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100",
    ];

    // Parity of the six left-hand digits of an EAN-13, selected by the first digit (L = set A, G = set B).
    private static readonly string[] FirstDigitParity =
    [
        "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL",
    ];

    /// <summary>
    /// The modules of an 8- or 13-digit EAN. Errors use the codes of the article EAN rules: <c>invalidFormat</c> (not only digits),
    /// <c>invalidLength</c> (neither 8 nor 13 digits, so a 12-digit UPC-A must be normalised first) and <c>invalidCheckDigit</c>.
    /// </summary>
    public static EanBarcodeResult Encode(string digits)
    {
        if (digits.Any(c => c is < '0' or > '9'))
        {
            return new EanBarcodeResult(null, "invalidFormat");
        }

        if (digits.Length is not (8 or 13))
        {
            return new EanBarcodeResult(null, "invalidLength");
        }

        if (CheckDigit(digits[..^1]) != digits[^1] - '0')
        {
            return new EanBarcodeResult(null, "invalidCheckDigit");
        }

        return new EanBarcodeResult(digits.Length == 13 ? EncodeEan13(digits) : EncodeEan8(digits), null);
    }

    /// <summary>The grouped digits printed under the bars: "4 006381 333931" for EAN-13, "9638 5074" for EAN-8.</summary>
    public static string Group(string ean) =>
        ean.Length == 13 ? $"{ean[0]} {ean[1..7]} {ean[7..]}" : $"{ean[..4]} {ean[4..]}";

    private static string EncodeEan13(string digits)
    {
        var parity = FirstDigitParity[digits[0] - '0'];
        var modules = new StringBuilder(113);
        modules.Append('0', Ean13LeftQuietZone).Append(Guard);
        for (var i = 0; i < 6; i++)
        {
            var digit = digits[i + 1] - '0';
            modules.Append(parity[i] == 'G' ? LeftEven[digit] : LeftOdd[digit]);
        }

        modules.Append(Centre);
        for (var i = 7; i < 13; i++)
        {
            modules.Append(Right[digits[i] - '0']);
        }

        return modules.Append(Guard).Append('0', Ean13RightQuietZone).ToString();
    }

    private static string EncodeEan8(string digits)
    {
        var modules = new StringBuilder(81);
        modules.Append('0', Ean8QuietZone).Append(Guard);
        for (var i = 0; i < 4; i++)
        {
            modules.Append(LeftOdd[digits[i] - '0']);
        }

        modules.Append(Centre);
        for (var i = 4; i < 8; i++)
        {
            modules.Append(Right[digits[i] - '0']);
        }

        return modules.Append(Guard).Append('0', Ean8QuietZone).ToString();
    }

    /// <summary>The GS1 modulo-10 check digit of the digits without it: weights 3 and 1 counted from the right.</summary>
    private static int CheckDigit(string body)
    {
        var sum = 0;
        for (var i = 0; i < body.Length; i++)
        {
            var digit = body[body.Length - 1 - i] - '0';
            sum += i % 2 == 0 ? digit * 3 : digit;
        }

        return (10 - sum % 10) % 10;
    }
}

/// <summary>The modules of a barcode (<see cref="EanBarcode.Encode"/>), or the error code and no modules.</summary>
public sealed record EanBarcodeResult(string? Modules, string? Error);
