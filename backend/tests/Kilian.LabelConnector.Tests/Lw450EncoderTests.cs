using Kilian.LabelConnector.Tests;

namespace Kilian.LabelConnector;

public sealed class Lw450EncoderTests
{
    private static byte[] Encode(LabelJobDocument document, PrinterProfile? profile = null)
    {
        using var output = new MemoryStream();
        new Lw450Encoder(profile ?? new PrinterProfile()).Encode(document, output);
        return output.ToArray();
    }

    [Fact]
    public void Writes_a_stream_for_a_matching_document()
    {
        var stream = Encode(TestDocuments.Single());

        Assert.NotEmpty(stream);
    }

    [Fact]
    public void Each_extra_copy_adds_the_same_number_of_bytes()
    {
        // The header is written once. Each copy is one label: TopOffsetLines blank lines, the raster lines and a form feed.
        var one = Encode(TestDocuments.Single(copies: 1));
        var two = Encode(TestDocuments.Single(copies: 2));
        var three = Encode(TestDocuments.Single(copies: 3));

        Assert.True(two.Length > one.Length);
        Assert.Equal(two.Length - one.Length, three.Length - two.Length);
    }

    [Fact]
    public void Encoding_is_deterministic()
    {
        var document = TestDocuments.Single(copies: 2);

        Assert.Equal(Encode(document), Encode(document));
    }

    [Fact]
    public void Refuses_a_document_of_another_dpi_and_writes_nothing()
    {
        using var output = new MemoryStream();
        var document = TestDocuments.Single(dpi: 600);

        Assert.Throws<LabelFormatMismatchException>(() => new Lw450Encoder(new PrinterProfile()).Encode(document, output));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Refuses_a_label_wider_than_the_head_and_writes_nothing()
    {
        using var output = new MemoryStream();
        var profile = new PrinterProfile { MaxLabelWidthMm = 25.4 };
        var document = TestDocuments.Single(widthMm: 30.0);

        Assert.Throws<LabelFormatMismatchException>(() => new Lw450Encoder(profile).Encode(document, output));
        Assert.Equal(0, output.Length);
    }

    // TODO(T076): the byte-exact LW450 streams for the three golden labels are compared once the printer spike has produced
    // them and they are reviewed against DYMO's LabelWriter 450 Series Technical Reference. Until then the command bytes are
    // not invented here.
    [Theory(Skip = "golden stream pending printer spike (T076)")]
    [InlineData(Golden.Ean13)]
    [InlineData(Golden.CustomEan13)]
    [InlineData(Golden.Ean8)]
    public void Matches_the_committed_golden_stream_byte_for_byte(string golden)
    {
        var document = TestDocuments.Of(new LabelJobEntry { Copies = 1, Image = Golden.Read(golden) });

        var stream = Encode(document);

        // TODO(T076): compare with Golden/<name>.lw450 once committed.
        Assert.Fail($"Golden stream for {golden} is not committed yet; {stream.Length} bytes produced.");
    }
}
