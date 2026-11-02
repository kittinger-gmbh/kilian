namespace Kilian.LabelConnector;

/// <summary>A 1-bit image: rows are packed MSB first, each row padded to whole bytes, 1 = black.</summary>
public sealed record PbmImage(int Width, int Height, byte[] Rows)
{
    /// <summary>Bytes per row, <c>(Width + 7) / 8</c>.</summary>
    public int RowBytes => (Width + 7) / 8;
}

/// <summary>Binary PBM (P4) reader. STUB: the body is T045.</summary>
public static class Pbm
{
    /// <summary>
    /// Parses a binary PBM whose size must be exactly <paramref name="expectedWidth"/> × <paramref name="expectedHeight"/>.
    /// Throws <see cref="InvalidDataException"/> for a bad header, a size mismatch or truncated data.
    /// </summary>
    public static PbmImage Parse(ReadOnlySpan<byte> data, int expectedWidth, int expectedHeight) =>
        throw new NotImplementedException("T045: Pbm.Parse is not implemented yet.");
}
