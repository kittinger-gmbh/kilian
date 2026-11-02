using Kilian.LabelConnector.Tests;

namespace Kilian.LabelConnector;

public sealed class PbmTests
{
    [Fact]
    public void Reads_a_golden_300_by_300_image()
    {
        var bytes = Golden.Read(Golden.Ean13);

        var image = Pbm.Parse(bytes, 300, 300);

        Assert.Equal(300, image.Width);
        Assert.Equal(300, image.Height);
        Assert.Equal(38, image.RowBytes);
        Assert.Equal(38 * 300, image.Rows.Length);
        Assert.Contains(image.Rows, b => b != 0);
    }

    [Fact]
    public void Packs_pixels_most_significant_bit_first_and_pads_rows()
    {
        // 10 px wide: two bytes per row. Pixel 0 is bit 7 of byte 0; pixel 9 is bit 6 of byte 1.
        var bytes = PbmFactory.Create(10, 1, (x, _) => x == 0 || x == 9);

        var image = Pbm.Parse(bytes, 10, 1);

        Assert.Equal(new byte[] { 0x80, 0x40 }, image.Rows);
    }

    [Fact]
    public void Rejects_a_different_width()
    {
        var bytes = Golden.Read(Golden.Ean13);

        Assert.Throws<InvalidDataException>(() => { Pbm.Parse(bytes, 301, 300); });
    }

    [Fact]
    public void Rejects_a_different_height()
    {
        var bytes = Golden.Read(Golden.Ean13);

        Assert.Throws<InvalidDataException>(() => { Pbm.Parse(bytes, 300, 299); });
    }

    [Theory]
    [InlineData("P5\n300 300\n")]
    [InlineData("P1\n300 300\n")]
    [InlineData("P4 300 300\n")]
    [InlineData("garbage")]
    public void Rejects_a_bad_header(string header)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(header).Concat(new byte[38 * 300]).ToArray();

        Assert.Throws<InvalidDataException>(() => { Pbm.Parse(bytes, 300, 300); });
    }

    [Fact]
    public void Rejects_truncated_pixel_data()
    {
        var bytes = Golden.Read(Golden.Ean13);
        var truncated = bytes[..^100];

        Assert.Throws<InvalidDataException>(() => { Pbm.Parse(truncated, 300, 300); });
    }
}
