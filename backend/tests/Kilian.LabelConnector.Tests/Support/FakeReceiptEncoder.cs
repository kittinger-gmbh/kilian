namespace Kilian.LabelConnector.Tests;

/// <summary>A receipt encoder that writes the pages back to back and can fail. It stands in for the Star raster encoder (T038).</summary>
internal sealed class FakeReceiptEncoder : IReceiptEncoder
{
    public Exception? Failure { get; set; }

    public int Encodes { get; private set; }

    public IReadOnlyList<byte[]>? LastPages { get; private set; }

    public void Encode(IReadOnlyList<byte[]> pages, Stream destination)
    {
        Encodes++;
        LastPages = pages;
        if (Failure is not null)
        {
            throw Failure;
        }

        foreach (var page in pages)
        {
            destination.Write(page);
        }
    }
}
