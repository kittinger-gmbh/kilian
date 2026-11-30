namespace Kilian.LabelConnector;

/// <summary>A 1-bit image: rows are packed MSB first, each row padded to whole bytes, 1 = black.</summary>
public sealed record PbmImage(int Width, int Height, byte[] Rows)
{
    /// <summary>Bytes per row, <c>(Width + 7) / 8</c>.</summary>
    public int RowBytes => (Width + 7) / 8;
}

/// <summary>
/// Binary PBM (P4) reader. KILIAN writes <c>P4\n{width} {height}\n</c> followed by the packed rows, so this reader is strict:
/// no comments, exactly one separator, and exactly as many data bytes as the size requires.
/// </summary>
public static class Pbm
{
    /// <summary>
    /// Parses a binary PBM whose size must be exactly <paramref name="expectedWidth"/> × <paramref name="expectedHeight"/>.
    /// Throws <see cref="InvalidDataException"/> for a bad header, a size mismatch or truncated data.
    /// </summary>
    public static PbmImage Parse(ReadOnlySpan<byte> data, int expectedWidth, int expectedHeight)
    {
        var position = 0;
        if (data.Length < 3 || data[0] != (byte)'P' || data[1] != (byte)'4' || data[2] != (byte)'\n')
        {
            throw new InvalidDataException("The image is not a binary PBM (P4) file.");
        }

        position = 3;
        var width = ReadNumber(data, ref position, (byte)' ');
        var height = ReadNumber(data, ref position, (byte)'\n');
        if (width != expectedWidth || height != expectedHeight)
        {
            throw new InvalidDataException($"The image is {width} x {height} px, expected {expectedWidth} x {expectedHeight} px.");
        }

        var rowBytes = (width + 7) / 8;
        var expectedLength = (long)rowBytes * height;
        var remaining = data.Length - position;
        if (remaining != expectedLength)
        {
            throw new InvalidDataException($"The image has {remaining} data bytes, expected {expectedLength}.");
        }

        return new PbmImage(width, height, data[position..].ToArray());
    }

    private static int ReadNumber(ReadOnlySpan<byte> data, ref int position, byte terminator)
    {
        var start = position;
        long value = 0;
        while (position < data.Length && data[position] is >= (byte)'0' and <= (byte)'9')
        {
            value = (value * 10) + (data[position] - (byte)'0');
            if (value > 100_000)
            {
                throw new InvalidDataException("The image size in the PBM header is not plausible.");
            }

            position++;
        }

        if (position == start || position >= data.Length || data[position] != terminator)
        {
            throw new InvalidDataException("The PBM header is malformed.");
        }

        position++;
        return (int)value;
    }
}
