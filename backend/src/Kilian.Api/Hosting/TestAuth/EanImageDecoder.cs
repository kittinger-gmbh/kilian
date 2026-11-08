using System.Globalization;
using System.Text;

namespace Kilian.Api.UnitTests.Labels;

/// <summary>
/// Reads a binary PBM (<c>P4</c>) and decodes the EAN-13 or EAN-8 barcode in it, the way a scanner would. It works on the
/// pixels only and does not use the encoder, so the golden images are checked by what they read back to, not by their bytes alone.
/// The code tables are written out again here on purpose. Compiled into the API for the E2E fake connector (research R12) and
/// referenced by the unit tests from here.
/// </summary>
public static class EanImageDecoder
{
    private const int Ean13BarModules = 95;
    private const int Ean8BarModules = 67;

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

    private static readonly string[] FirstDigitParity =
    [
        "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL",
    ];

    /// <summary>The decoded digits, the row they were read from, the first and last black pixel of that row and the module width in pixels.</summary>
    public sealed record Scan(string Digits, int Row, int FirstBlackX, int LastBlackX, int ModuleWidth);

    /// <summary>Reads a <c>P4</c> image. The result is indexed <c>[x, y]</c>, true is black. The data must have exactly the size the header says.</summary>
    public static bool[,] ReadPbm(byte[] pbm, out int width, out int height)
    {
        var position = 0;
        if (ReadToken(pbm, ref position) != "P4")
        {
            throw new FormatException("The image is not a binary PBM (P4).");
        }

        width = int.Parse(ReadToken(pbm, ref position), CultureInfo.InvariantCulture);
        height = int.Parse(ReadToken(pbm, ref position), CultureInfo.InvariantCulture);
        position++;

        var rowBytes = (width + 7) / 8;
        if (pbm.Length - position != rowBytes * height)
        {
            throw new FormatException($"The PBM data has {pbm.Length - position} bytes, expected {rowBytes * height}.");
        }

        var black = new bool[width, height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = pbm[position + y * rowBytes + x / 8];
                black[x, y] = (value & (0x80 >> (x % 8))) != 0;
            }
        }

        return black;
    }

    /// <summary>The first row of the image that reads as a complete EAN, or null.</summary>
    public static Scan? ScanPbm(byte[] pbm)
    {
        var black = ReadPbm(pbm, out var width, out var height);
        for (var y = 0; y < height; y++)
        {
            var scan = ScanRow(black, width, y);
            if (scan is not null)
            {
                return scan;
            }
        }

        return null;
    }

    /// <summary>The digits of the barcode in the image, or null when no complete, check-digit-valid EAN is found.</summary>
    public static string? Decode(byte[] pbm) => ScanPbm(pbm)?.Digits;

    /// <summary>A binary PBM of the given size; <paramref name="isBlack"/> is called with <c>(x, y)</c>.</summary>
    public static byte[] BuildPbm(int width, int height, Func<int, int, bool> isBlack)
    {
        var rowBytes = (width + 7) / 8;
        var header = Encoding.ASCII.GetBytes($"P4\n{width} {height}\n");
        var data = new byte[header.Length + rowBytes * height];
        header.CopyTo(data, 0);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (isBlack(x, y))
                {
                    data[header.Length + y * rowBytes + x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }
        }

        return data;
    }

    private static Scan? ScanRow(bool[,] black, int width, int y)
    {
        var first = -1;
        var last = -1;
        for (var x = 0; x < width; x++)
        {
            if (black[x, y])
            {
                first = first < 0 ? x : first;
                last = x;
            }
        }

        if (first < 0)
        {
            return null;
        }

        // The start guard is one module wide, so its width is the module width.
        var moduleWidth = 0;
        while (first + moduleWidth < width && black[first + moduleWidth, y])
        {
            moduleWidth++;
        }

        var span = last - first + 1;
        if (span % moduleWidth != 0)
        {
            return null;
        }

        var modules = span / moduleWidth;
        var bits = new StringBuilder(modules);
        for (var i = 0; i < modules; i++)
        {
            bits.Append(black[first + i * moduleWidth + moduleWidth / 2, y] ? '1' : '0');
        }

        var digits = modules switch
        {
            Ean13BarModules => DecodeEan13(bits.ToString()),
            Ean8BarModules => DecodeEan8(bits.ToString()),
            _ => null,
        };

        return digits is null ? null : new Scan(digits, y, first, last, moduleWidth);
    }

    private static string? DecodeEan13(string bits)
    {
        if (!At(bits, 0, "101") || !At(bits, 45, "01010") || !At(bits, 92, "101"))
        {
            return null;
        }

        var leftDigits = new StringBuilder(6);
        var parity = new StringBuilder(6);
        for (var i = 0; i < 6; i++)
        {
            var segment = bits.Substring(3 + 7 * i, 7);
            var odd = Array.IndexOf(LeftOdd, segment);
            if (odd >= 0)
            {
                leftDigits.Append(odd);
                parity.Append('L');
                continue;
            }

            var even = Array.IndexOf(LeftEven, segment);
            if (even < 0)
            {
                return null;
            }

            leftDigits.Append(even);
            parity.Append('G');
        }

        var firstDigit = Array.IndexOf(FirstDigitParity, parity.ToString());
        if (firstDigit < 0)
        {
            return null;
        }

        var rightDigits = new StringBuilder(6);
        for (var i = 0; i < 6; i++)
        {
            var digit = Array.IndexOf(Right, bits.Substring(50 + 7 * i, 7));
            if (digit < 0)
            {
                return null;
            }

            rightDigits.Append(digit);
        }

        var digits = firstDigit.ToString(CultureInfo.InvariantCulture) + leftDigits + rightDigits;
        return CheckDigit(digits[..12]) == digits[12] - '0' ? digits : null;
    }

    private static string? DecodeEan8(string bits)
    {
        if (!At(bits, 0, "101") || !At(bits, 31, "01010") || !At(bits, 64, "101"))
        {
            return null;
        }

        var digits = new StringBuilder(8);
        for (var i = 0; i < 4; i++)
        {
            var digit = Array.IndexOf(LeftOdd, bits.Substring(3 + 7 * i, 7));
            if (digit < 0)
            {
                return null;
            }

            digits.Append(digit);
        }

        for (var i = 0; i < 4; i++)
        {
            var digit = Array.IndexOf(Right, bits.Substring(36 + 7 * i, 7));
            if (digit < 0)
            {
                return null;
            }

            digits.Append(digit);
        }

        var text = digits.ToString();
        return CheckDigit(text[..7]) == text[7] - '0' ? text : null;
    }

    private static bool At(string bits, int start, string pattern) =>
        string.CompareOrdinal(bits, start, pattern, 0, pattern.Length) == 0;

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

    private static string ReadToken(byte[] data, ref int position)
    {
        while (position < data.Length && IsWhitespace(data[position]))
        {
            position++;
        }

        var start = position;
        while (position < data.Length && !IsWhitespace(data[position]))
        {
            position++;
        }

        return Encoding.ASCII.GetString(data, start, position - start);
    }

    private static bool IsWhitespace(byte value) => value is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t';
}
