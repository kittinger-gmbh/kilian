using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Kilian.Api.Labels;

namespace Kilian.Api.UnitTests.Labels;

public sealed class LabelJobDocumentTests
{
    private static readonly LabelJobEntry[] Entries =
    [
        new(3, Pbm(0x00)),
        new(1, Pbm(0xFF)),
        new(50, Pbm(0x0F)),
    ];

    [Fact]
    public void ToGzip_IsGzipCompressed()
    {
        var gzip = LabelJobDocument.ToGzip(Entries);

        Assert.Equal(0x1f, gzip[0]);
        Assert.Equal(0x8b, gzip[1]);
    }

    [Fact]
    public void Document_HasTheLabelFormatBlock()
    {
        var format = Document(LabelJobDocument.ToJson(Entries)).GetProperty("format");

        Assert.Equal(25.4, format.GetProperty("widthMm").GetDouble());
        Assert.Equal(25.4, format.GetProperty("heightMm").GetDouble());
        Assert.Equal(300, format.GetProperty("dpi").GetInt32());
    }

    [Fact]
    public void Document_HasOneEntryPerItemInRequestOrder_WithCopies()
    {
        var labels = Document(LabelJobDocument.ToJson(Entries)).GetProperty("labels");

        Assert.Equal(3, labels.GetArrayLength());
        Assert.Equal(3, labels[0].GetProperty("copies").GetInt32());
        Assert.Equal(1, labels[1].GetProperty("copies").GetInt32());
        Assert.Equal(50, labels[2].GetProperty("copies").GetInt32());
    }

    [Fact]
    public void Document_CarriesEachImageAsBase64Pbm_InOrder()
    {
        var labels = Document(LabelJobDocument.ToJson(Entries)).GetProperty("labels");

        for (var i = 0; i < Entries.Length; i++)
        {
            var image = Convert.FromBase64String(labels[i].GetProperty("image").GetString()!);
            Assert.Equal(Entries[i].Pbm, image);
            Assert.Equal("P4\n300 300\n", Encoding.ASCII.GetString(image, 0, 11));
        }
    }

    [Fact]
    public void Gzip_DecompressesToTheSameDocumentAsJson()
    {
        var json = LabelJobDocument.ToJson(Entries);

        var decompressed = Encoding.UTF8.GetString(Gunzip(LabelJobDocument.ToGzip(Entries)));

        Assert.Equal(json, decompressed);
    }

    [Fact]
    public void Gzip_OfFiveHundredLabels_StaysAroundOneMegabyte()
    {
        // Mostly white 1-bit images compress well (research R5): 500 articles stay around 1 MB on the wire.
        var many = Enumerable.Range(0, 500).Select(_ => new LabelJobEntry(1, Pbm(0x00))).ToList();

        var gzip = LabelJobDocument.ToGzip(many);

        Assert.True(gzip.Length < 1_000_000, $"The job document is {gzip.Length} bytes.");
    }

    private static JsonElement Document(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static byte[] Gunzip(byte[] gzip)
    {
        using var input = new MemoryStream(gzip);
        using var stream = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>A P4 image of 300 × 300 px whose data bytes all have the given value; only the document is under test here.</summary>
    private static byte[] Pbm(byte fill)
    {
        var header = Encoding.ASCII.GetBytes("P4\n300 300\n");
        var data = Enumerable.Repeat(fill, 38 * 300).ToArray();
        return header.Concat(data).ToArray();
    }
}
