using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Kilian.Api.Labels;

namespace Kilian.Api.UnitTests.Labels;

/// <summary>
/// The label layout (research R4). The golden PBM files under <c>Golden/</c> are produced by T031 and committed after a visual review;
/// until they exist the golden tests fail on the missing file. The structural tests check the PBM header, the 300 × 300 px size, the
/// 1 mm safe area, the whole-pixel modules and the widest price.
/// </summary>
public sealed class LabelRendererTests
{
    // LabelFormat.S0929120 (T031): 25,4 × 25,4 mm at 300 dpi = 300 × 300 px, 1 mm = 12 px safe margin on every side.
    private const int SizePx = 300;
    private const int SafeMarginPx = 12;
    private const int PbmHeaderLength = 11; // "P4\n300 300\n"
    private const int BytesPerRow = 38; // 300 px in 1 bit each, rounded up to whole bytes

    public static TheoryData<string, string, string> Labels => new()
    {
        { "4006381333931", "9.90", "ean13-4006381333931-price-9-90.pbm" },
        { "96385074", "1234.50", "ean8-96385074-price-1234-50.pbm" },
        { "2100000000012", "9999.99", "ean13-2100000000012-price-9999-99.pbm" },
    };

    public static TheoryData<string, string> Inputs => new()
    {
        { "4006381333931", "9.90" },
        { "96385074", "1234.50" },
        { "2100000000012", "9999.99" },
    };

    [Theory]
    [MemberData(nameof(Labels))]
    public void Render_MatchesTheGoldenImage(string ean, string price, string golden)
    {
        var path = GoldenPath(golden);
        Assert.True(File.Exists(path), $"Golden image missing: {path}. T031 renders it; review it visually, then commit it.");

        var expected = File.ReadAllBytes(path);
        var actual = Render(ean, price);

        Assert.Equal(expected.Length, actual.Length);
        Assert.Equal(expected, actual);
        Assert.Equal(ean, EanImageDecoder.Decode(expected));
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void Pbm_IsBinaryP4_At300x300(string ean, string price)
    {
        var pbm = Render(ean, price);

        Assert.Equal("P4\n300 300\n", Encoding.ASCII.GetString(pbm, 0, PbmHeaderLength));
        Assert.Equal(PbmHeaderLength + BytesPerRow * SizePx, pbm.Length);
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void NothingIsDrawnInTheSafeMargin(string ean, string price)
    {
        AssertInsideSafeMargin(Render(ean, price));
    }

    [Fact]
    public void WidestPrice_FitsTheSafeAreaAndStillReadsBack()
    {
        // "€ 9.999,99" is the widest price the label can carry (LabelPrice.Max); 4444,44 has the widest digits.
        var pbm = Render("2100000000012", "9999.99");

        AssertInsideSafeMargin(pbm);
        Assert.Equal("2100000000012", EanImageDecoder.Decode(pbm));

        var widestDigits = Render("2100000000012", "4444.44");
        AssertInsideSafeMargin(widestDigits);
        Assert.Equal("2100000000012", EanImageDecoder.Decode(widestDigits));
    }

    [Fact]
    public void Ean13_IsDrawnWithWholePixelModules_TwoPixelsWide()
    {
        // 113 modules × 2 px = 226 px: 11 quiet modules, 95 bars, 7 quiet modules.
        AssertWholeModules(Render("4006381333931", "9.90"), moduleWidth: 2, leftQuietModules: 11, rightQuietModules: 7, totalPixels: 226);
    }

    [Fact]
    public void Ean8_IsDrawnWithWholePixelModules_ThreePixelsWide()
    {
        // 81 modules × 3 px = 243 px: 7 quiet modules, 67 bars, 7 quiet modules.
        AssertWholeModules(Render("96385074", "1234.50"), moduleWidth: 3, leftQuietModules: 7, rightQuietModules: 7, totalPixels: 243);
    }

    [Theory]
    [InlineData("4006381333931", 2)]
    [InlineData("96385074", 3)]
    public void Decoder_ReadsASyntheticBarcodeBack(string ean, int moduleWidth)
    {
        // Self-check of the test decoder on a barcode drawn straight from the module pattern, before any renderer exists.
        var modules = EanBarcode.Encode(ean).Modules!;
        var widthPx = modules.Length * moduleWidth;
        var left = (SizePx - widthPx) / 2;
        var pbm = EanImageDecoder.BuildPbm(SizePx, SizePx, (x, y) =>
            y is >= 20 and < 200
            && x >= left && x < left + widthPx
            && modules[(x - left) / moduleWidth] == '1');

        Assert.Equal(ean, EanImageDecoder.Decode(pbm));
    }

    public static TheoryData<string> PriceLessEans => new()
    {
        { "4006381333931" },
        { "2100000000012" },
        { "96385074" },
    };

    [Theory]
    [MemberData(nameof(PriceLessEans))]
    public void Render_WithoutPrice_KeepsTheBarcodeAndDrawsNoPriceLine(string ean)
    {
        // The customer card label (FR-048): same size and symbology path, no price line. Above the price line (PriceTop = 196 px in
        // LabelRenderer) the image is identical to the priced label; the price line itself is blank.
        const int priceTopPx = 196;
        var priced = EanImageDecoder.ReadPbm(Render(ean, "9.90"), out _, out _);
        var pbm = LabelRenderer.Render(ean, price: null).ToPbm();

        Assert.Equal("P4\n300 300\n", Encoding.ASCII.GetString(pbm, 0, PbmHeaderLength));
        Assert.Equal(PbmHeaderLength + BytesPerRow * SizePx, pbm.Length);
        AssertInsideSafeMargin(pbm);
        Assert.Equal(ean, EanImageDecoder.Decode(pbm));

        var black = EanImageDecoder.ReadPbm(pbm, out var width, out var height);
        Assert.Equal(SizePx, width);
        Assert.Equal(SizePx, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (y < priceTopPx)
                {
                    Assert.Equal(priced[x, y], black[x, y]);
                }
                else
                {
                    Assert.False(black[x, y], $"Ink on the price line at ({x},{y}).");
                }
            }
        }
    }

    private static void AssertInsideSafeMargin(byte[] pbm)
    {
        var black = EanImageDecoder.ReadPbm(pbm, out var width, out var height);
        Assert.Equal(SizePx, width);
        Assert.Equal(SizePx, height);

        var violations = new List<string>();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var inside = x >= SafeMarginPx && y >= SafeMarginPx && x < SizePx - SafeMarginPx && y < SizePx - SafeMarginPx;
                if (black[x, y] && !inside)
                {
                    violations.Add($"({x},{y})");
                }
            }
        }

        Assert.True(violations.Count == 0, "Ink in the 1 mm safe margin at " + string.Join(" ", violations.Take(10)));
    }

    private static void AssertWholeModules(byte[] pbm, int moduleWidth, int leftQuietModules, int rightQuietModules, int totalPixels)
    {
        var scan = EanImageDecoder.ScanPbm(pbm);
        Assert.NotNull(scan);
        Assert.Equal(moduleWidth, scan.ModuleWidth);

        var black = EanImageDecoder.ReadPbm(pbm, out _, out _);
        var barPixels = scan.LastBlackX - scan.FirstBlackX + 1;
        Assert.Equal(barPixels, (barPixels / moduleWidth) * moduleWidth);

        // Every run of ink and of space between the first and last bar is a whole number of modules.
        var run = 0;
        for (var x = scan.FirstBlackX; x <= scan.LastBlackX; x++)
        {
            run++;
            if (x == scan.LastBlackX || black[x + 1, scan.Row] != black[x, scan.Row])
            {
                Assert.Equal(0, run % moduleWidth);
                run = 0;
            }
        }

        var quietLeft = leftQuietModules * moduleWidth;
        var quietRight = rightQuietModules * moduleWidth;
        Assert.Equal(totalPixels, (scan.LastBlackX + 1 + quietRight) - (scan.FirstBlackX - quietLeft));
    }

    private static byte[] Render(string ean, string price) =>
        LabelRenderer.Render(ean, decimal.Parse(price, CultureInfo.InvariantCulture)).ToPbm();

    private static string GoldenPath(string name, [CallerFilePath] string? thisFile = null) =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "Golden", name);
}
