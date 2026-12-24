namespace Kilian.Api.Company;

/// <summary>A decoded binary PBM logo: the raster exactly as in the file, every row padded to whole bytes, 1 = black.</summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Data">The raster bytes, <c>((Width + 7) / 8) * Height</c> long.</param>
public sealed record PbmImage(int Width, int Height, byte[] Data);

/// <summary>
/// Parses and validates the company logo, a binary PBM (<c>P4</c>) of at most 576 x 200 pixels and 16.000 bytes (data-model
/// "CompanyProfile", feature 012, T009). The size is checked first, then the header and the exact raster length.
/// </summary>
public static class Pbm
{
    /// <summary>The largest logo in bytes, the same bound as the <c>LogoPbm</c> check constraint.</summary>
    public const int MaxBytes = 16_000;

    /// <summary>The widest logo in pixels, the width of the 576 px printer head.</summary>
    public const int MaxWidth = 576;

    /// <summary>The tallest logo in pixels.</summary>
    public const int MaxHeight = 200;

    /// <summary>Error code: not a binary PBM, the header is wrong, or the raster is truncated or has extra bytes.</summary>
    public const string InvalidPbm = "invalidPbm";

    /// <summary>Error code: the file is above 16.000 bytes, or its width or height is above the limits.</summary>
    public const string LogoTooLarge = "logoTooLarge";

    /// <summary>Parses a logo. On success <paramref name="error"/> is <c>null</c>; on refusal <paramref name="image"/> is <c>null</c>.</summary>
    /// <param name="data">The uploaded file.</param>
    /// <param name="image">The decoded logo when accepted.</param>
    /// <param name="error"><c>invalidPbm</c> or <c>logoTooLarge</c> when refused.</param>
    /// <returns><c>true</c> when the logo is a valid binary PBM within the limits.</returns>
    public static bool TryParse(byte[] data, out PbmImage? image, out string? error)
    {
        image = null;
        error = null;

        if (data.Length > MaxBytes)
        {
            error = LogoTooLarge;
            return false;
        }

        if (data.Length < 2 || data[0] != (byte)'P' || data[1] != (byte)'4')
        {
            error = InvalidPbm;
            return false;
        }

        var position = 2;
        if (!TryReadNumber(data, ref position, out var width) || !TryReadNumber(data, ref position, out var height))
        {
            error = InvalidPbm;
            return false;
        }

        // Exactly one whitespace byte separates the height from the raster.
        if (position >= data.Length || !IsWhitespace(data[position]))
        {
            error = InvalidPbm;
            return false;
        }

        position++;

        if (width == 0 || height == 0)
        {
            error = InvalidPbm;
            return false;
        }

        if (width > MaxWidth || height > MaxHeight)
        {
            error = LogoTooLarge;
            return false;
        }

        var rasterLength = ((width + 7) / 8) * height;
        if (data.Length - position != rasterLength)
        {
            error = InvalidPbm;
            return false;
        }

        image = new PbmImage(width, height, data[position..]);
        return true;
    }

    /// <summary>Reads a decimal number after skipping whitespace and comments; at most nine digits.</summary>
    private static bool TryReadNumber(byte[] data, ref int position, out int value)
    {
        value = 0;
        SkipWhitespaceAndComments(data, ref position);

        var digits = 0;
        long number = 0;
        while (position < data.Length && data[position] is >= (byte)'0' and <= (byte)'9')
        {
            number = number * 10 + (data[position] - (byte)'0');
            digits++;
            position++;
            if (digits > 9)
            {
                return false;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        value = (int)number;
        return true;
    }

    private static void SkipWhitespaceAndComments(byte[] data, ref int position)
    {
        while (position < data.Length)
        {
            if (IsWhitespace(data[position]))
            {
                position++;
            }
            else if (data[position] == (byte)'#')
            {
                while (position < data.Length && data[position] != (byte)'\n')
                {
                    position++;
                }
            }
            else
            {
                return;
            }
        }
    }

    private static bool IsWhitespace(byte value) => value is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or (byte)'\v' or (byte)'\f';
}
