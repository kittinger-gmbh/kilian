namespace Kilian.Api.Labels;

/// <summary>
/// Lays out one label (research R4): the barcode, the grouped digits under it and the centred bold price, all inside the 1 mm safe area.
/// Everything is drawn in whole pixels; the barcode modules are 2 px (EAN-13) or 3 px (EAN-8) wide.
/// </summary>
public static class LabelRenderer
{
    private const int BarcodeTop = 26;
    private const int BarHeightPx = 118; // about 10 mm
    private const int GuardExtensionModules = 5; // guard bars are this many modules longer than the other bars
    private const int DigitsGap = 6; // below the guard bars
    private const int PriceTop = 196;
    private const int DigitGlyphSpacing = 2;
    private const int PriceGlyphSpacing = 1;

    /// <summary>
    /// Renders the label for an EAN (8 or 13 digits, normalised) and a price. Without a price (<c>null</c>, the customer card label of
    /// feature 015, FR-048) the price line stays blank; the barcode and its digits are laid out the same way.
    /// </summary>
    public static LabelImage Render(string ean, decimal? price) => Render(ean, price, LabelFormat.S0929120);

    public static LabelImage Render(string ean, decimal? price, LabelFormat format)
    {
        var encoded = EanBarcode.Encode(ean);
        if (encoded.Modules is null)
        {
            throw new ArgumentException($"The EAN cannot be encoded: {encoded.Error}.", nameof(ean));
        }

        var image = new LabelImage(format.WidthPx, format.HeightPx);
        var guardBottom = DrawBarcode(image, format, ean, encoded.Modules);
        DrawCentred(image, format, LabelGlyphs.Digits, EanBarcode.Group(ean), guardBottom + DigitsGap, DigitGlyphSpacing);
        if (price is { } amount)
        {
            DrawCentred(image, format, LabelGlyphs.Price, LabelPrice.Format(amount), PriceTop, PriceGlyphSpacing);
        }

        return image;
    }

    /// <summary>Draws the bars and returns the y just below the guard bars.</summary>
    private static int DrawBarcode(LabelImage image, LabelFormat format, string ean, string modules)
    {
        var moduleWidth = format.SafeWidthPx / modules.Length;
        var widthPx = modules.Length * moduleWidth;
        var left = format.SafeMarginPx + (format.SafeWidthPx - widthPx) / 2;

        var leftQuiet = ean.Length == 13 ? EanBarcode.Ean13LeftQuietZone : EanBarcode.Ean8QuietZone;
        var rightQuiet = ean.Length == 13 ? EanBarcode.Ean13RightQuietZone : EanBarcode.Ean8QuietZone;
        var barModules = modules.Length - leftQuiet - rightQuiet; // 95 or 67
        var centreStart = ean.Length == 13 ? 45 : 31; // module index inside the bars; the centre guard is 5 modules wide

        var guardExtension = GuardExtensionModules * moduleWidth;
        for (var m = 0; m < modules.Length; m++)
        {
            if (modules[m] != '1')
            {
                continue;
            }

            var barIndex = m - leftQuiet;
            var isGuard = barIndex < 3 || barIndex >= barModules - 3 || (barIndex >= centreStart && barIndex < centreStart + 5);
            image.FillRect(left + m * moduleWidth, BarcodeTop, moduleWidth, BarHeightPx + (isGuard ? guardExtension : 0));
        }

        return BarcodeTop + BarHeightPx + guardExtension;
    }

    private static void DrawCentred(LabelImage image, LabelFormat format, LabelGlyphSet glyphs, string text, int top, int spacing)
    {
        var width = text.Sum(c => Glyph(glyphs, c).Width) + spacing * (text.Length - 1);
        if (width > format.SafeWidthPx || top + glyphs.Height > format.HeightPx - format.SafeMarginPx)
        {
            throw new ArgumentOutOfRangeException(nameof(text), $"The text \"{text}\" does not fit the safe area of the label.");
        }

        var x = (format.WidthPx - width) / 2;
        foreach (var c in text)
        {
            var glyph = Glyph(glyphs, c);
            image.DrawBitmap(x, top, glyph.Width, glyph.Rows);
            x += glyph.Width + spacing;
        }
    }

    private static LabelGlyph Glyph(LabelGlyphSet glyphs, char c) =>
        glyphs.TryGet(c, out var glyph)
            ? glyph
            : throw new ArgumentException($"The character '{c}' has no glyph on the label.", nameof(c));
}
