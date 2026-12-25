namespace Kilian.LabelConnector;

/// <summary>Turns the pages of a receipt job into the bytes the TSP143 takes (research R11).</summary>
public interface IReceiptEncoder
{
    /// <summary>
    /// Writes the pages (binary PBM P4, 576 px wide), in order with a cut after each, to <paramref name="destination"/>. Throws before the
    /// first byte when a page is not usable.
    /// </summary>
    void Encode(IReadOnlyList<byte[]> pages, Stream destination);
}

/// <summary>
/// Stands in for the Star raster encoder (T038), whose bytes are fixed by spike S2. Every receipt job fails with <c>printerError</c>
/// until it is replaced.
/// </summary>
public sealed class UnimplementedReceiptEncoder : IReceiptEncoder
{
    /// <inheritdoc />
    public void Encode(IReadOnlyList<byte[]> pages, Stream destination) =>
        throw new NotSupportedException("Star raster encoding is not implemented yet (spike S2)");
}
