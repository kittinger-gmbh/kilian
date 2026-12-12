using System.Globalization;

namespace Kilian.Api.Articles;

/// <summary>
/// The EAN rules (research R3, R5): normalisation, the GS1 check digit and the custom number block. The frontend has the same rules in
/// <c>frontend/src/sections/articles/ean.ts</c>; both sides are tested with the same vectors.
/// </summary>
public static class Ean
{
    /// <summary>The first seven digits of every custom EAN; the database computes <see cref="ArticleEan.IsCustom"/> from the same prefix.</summary>
    public const string CustomPrefix = "2100000";

    /// <summary>The largest number of the custom sequence; a custom EAN carries five digits for it.</summary>
    public const int MaxCustomNumber = 99999;

    /// <summary>
    /// Normalises a typed or scanned EAN: spaces and hyphens are removed, a 12-digit UPC-A gets a leading <c>0</c> and the check digit is
    /// verified. Returns the normalised EAN, or the error code (<c>invalidFormat</c>, <c>invalidLength</c>, <c>invalidCheckDigit</c>).
    /// </summary>
    public static EanResult Normalise(string input)
    {
        var digits = input.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (digits.Any(c => c is < '0' or > '9'))
        {
            return new EanResult(null, "invalidFormat");
        }

        var ean = digits.Length switch
        {
            8 or 13 => digits,
            12 => "0" + digits,
            _ => null,
        };
        if (ean is null)
        {
            return new EanResult(null, "invalidLength");
        }

        return CheckDigit(ean[..^1]) != ean[^1] - '0'
            ? new EanResult(null, "invalidCheckDigit")
            : new EanResult(ean, null);
    }

    /// <summary>True for a normalised EAN of 13 digits starting with <see cref="CustomPrefix"/>.</summary>
    public static bool IsCustom(string ean) => ean.Length == 13 && ean.StartsWith(CustomPrefix, StringComparison.Ordinal);

    /// <summary>The custom EAN for a sequence number: the prefix, the number as five digits and the check digit.</summary>
    public static string BuildCustom(int number)
    {
        if (number is < 0 or > MaxCustomNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A custom number is 0 to 99999.");
        }

        var body = CustomPrefix + number.ToString("D5", CultureInfo.InvariantCulture);
        return body + CheckDigit(body);
    }

    /// <summary>The GS1 modulo-10 check digit of the digits without it: weights 3 and 1 counted from the right.</summary>
    internal static int CheckDigit(string body)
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

/// <summary>The outcome of <see cref="Ean.Normalise"/>: the normalised EAN when valid, otherwise the error code and no EAN.</summary>
public sealed record EanResult(string? Ean, string? Error);
