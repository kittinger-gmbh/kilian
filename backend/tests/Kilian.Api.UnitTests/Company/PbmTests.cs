using System.Text;
using Kilian.Api.Company;

namespace Kilian.Api.UnitTests.Company;

/// <summary>
/// The company logo is a binary PBM (<c>P4</c>), at most 576 x 200 pixels and 16.000 bytes (data-model "CompanyProfile", feature 012, T009).
/// Written before <c>Kilian.Api.Company.Pbm</c> (T020): the parser does not exist yet, so the project fails to compile until then.
/// </summary>
/// <remarks>
/// API under test: <c>Pbm.TryParse(byte[] data, out PbmImage? image, out string? error)</c>. On success <c>image</c> has
/// <c>Width</c>, <c>Height</c> and <c>Data</c> (the raster as in the file, every row padded to whole bytes, 1 = black) and <c>error</c> is
/// <c>null</c>. On refusal <c>error</c> is <c>invalidPbm</c> (not a binary PBM, header missing or wrong, raster truncated) or
/// <c>logoTooLarge</c> (width above 576, height above 200, or more than 16.000 bytes, checked before the header is read).
/// </remarks>
public sealed class PbmTests
{
    /// <summary>A binary PBM of the given size with every raster byte set to <paramref name="fill"/>.</summary>
    private static byte[] Pbm4(int width, int height, byte fill = 0x00)
    {
        var header = Encoding.ASCII.GetBytes($"P4\n{width} {height}\n");
        var raster = Enumerable.Repeat(fill, ((width + 7) / 8) * height).ToArray();
        return [.. header, .. raster];
    }

    private static void AssertRefused(byte[] data, string expectedError)
    {
        var accepted = Pbm.TryParse(data, out var image, out var error);

        Assert.False(accepted);
        Assert.Null(image);
        Assert.Equal(expectedError, error);
    }

    [Fact]
    public void AcceptsABinaryLogoOfTheMaximumSize()
    {
        var accepted = Pbm.TryParse(Pbm4(576, 200), out var image, out var error);

        Assert.True(accepted);
        Assert.Null(error);
        Assert.NotNull(image);
        Assert.Equal(576, image.Width);
        Assert.Equal(200, image.Height);
        Assert.Equal(72 * 200, image.Data.Length);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(9, 3)]
    [InlineData(576, 1)]
    [InlineData(1, 200)]
    public void AcceptsBinaryLogosWithinTheLimits(int width, int height)
    {
        var accepted = Pbm.TryParse(Pbm4(width, height), out var image, out var error);

        Assert.True(accepted);
        Assert.Null(error);
        Assert.NotNull(image);
        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        Assert.Equal(((width + 7) / 8) * height, image.Data.Length);
    }

    [Fact]
    public void RejectsTheTextFormat()
    {
        var text = Encoding.ASCII.GetBytes("P1\n8 1\n01010101\n");

        AssertRefused(text, "invalidPbm");
    }

    [Fact]
    public void RejectsAWidthAboveTheMaximum()
    {
        AssertRefused(Pbm4(577, 200), "logoTooLarge");
    }

    [Fact]
    public void RejectsAHeightAboveTheMaximum()
    {
        AssertRefused(Pbm4(576, 201), "logoTooLarge");
    }

    [Fact]
    public void RejectsATruncatedRaster()
    {
        var full = Pbm4(576, 200);
        var truncated = full[..^10];

        AssertRefused(truncated, "invalidPbm");
    }

    [Fact]
    public void RejectsAMissingHeader()
    {
        // Raster bytes only, without "P4" and the dimensions.
        var raster = new byte[72 * 200];

        AssertRefused(raster, "invalidPbm");
    }

    [Fact]
    public void RejectsMoreThan16000Bytes()
    {
        // A valid header and raster followed by padding: the file is too big whatever it contains.
        var oversized = Pbm4(576, 200).Concat(new byte[2000]).ToArray();

        AssertRefused(oversized, "logoTooLarge");
    }
}
