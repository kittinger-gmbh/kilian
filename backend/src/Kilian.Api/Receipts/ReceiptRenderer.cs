using Kilian.Api.Company;

namespace Kilian.Api.Receipts;

/// <summary>
/// Renders a receipt as a 1-bit image 576 dots wide (feature 012, research R10). Pure and deterministic: the same model always gives
/// the same bytes. The text is the bundled Spleen 12 x 24 font (48 columns; the total is drawn at double width and height, 24 columns); bold is drawn twice, one pixel apart.
/// </summary>
public static class ReceiptRenderer
{
    public const int WidthPx = 576;
    public const int Columns = ReceiptLayout.Columns;

    /// <summary>The rows in order and the tax table, exactly what <see cref="Render"/> draws.</summary>
    public static ReceiptDocument Describe(ReceiptModel model)
    {
        var layout = ReceiptLayout.Build(model);
        return new ReceiptDocument(layout.Rows, layout.TaxTable);
    }

    /// <summary>Draws the receipt.</summary>
    public static ReceiptImage Render(ReceiptModel model)
    {
        var layout = ReceiptLayout.Build(model);
        var image = new ReceiptImage(WidthPx, layout.Height);
        foreach (var row in layout.Rows)
        {
            switch (row.Style)
            {
                case ReceiptRowStyle.Regular:
                    DrawText(image, row.Text, 0, row.Top, bold: false, scale: 1);
                    break;
                case ReceiptRowStyle.Bold:
                    DrawText(image, row.Text, 0, row.Top, bold: true, scale: 1);
                    break;
                case ReceiptRowStyle.DoubleHeight:
                    DrawText(image, row.Text, 0, row.Top, bold: false, scale: 2);
                    break;
                case ReceiptRowStyle.Band:
                    DrawBand(image, row);
                    break;
                case ReceiptRowStyle.Logo:
                    DrawLogo(image, model.Company.LogoPbm, row.Top);
                    break;
                case ReceiptRowStyle.Qr:
                    QrImage.Draw(image, model.Signature!.QrData!, row.Top);
                    break;
            }
        }

        return image;
    }

    private static void DrawText(ReceiptImage image, string text, int left, int top, bool bold, int scale)
    {
        var font = BitmapFont.Spleen;
        for (var i = 0; i < text.Length; i++)
        {
            var glyph = font.Glyph(text[i]);
            var x0 = left + i * BitmapFont.CellWidth * scale;
            for (var gy = 0; gy < BitmapFont.CellHeight; gy++)
            {
                for (var gx = 0; gx < BitmapFont.CellWidth; gx++)
                {
                    if (!glyph[gy * BitmapFont.CellWidth + gx])
                    {
                        continue;
                    }

                    for (var dy = 0; dy < scale; dy++)
                    {
                        for (var dx = 0; dx < scale; dx++)
                        {
                            image.Set(x0 + gx * scale + dx, top + gy * scale + dy);
                            if (bold)
                            {
                                image.Set(x0 + gx * scale + dx + 1, top + gy * scale + dy);
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>A bordered band across the full width with the bold text centred in it.</summary>
    private static void DrawBand(ReceiptImage image, ReceiptRow row)
    {
        const int border = 3;
        image.FillRect(0, row.Top, image.Width, border);
        image.FillRect(0, row.Top + row.Height - border, image.Width, border);
        image.FillRect(0, row.Top, border, row.Height);
        image.FillRect(image.Width - border, row.Top, border, row.Height);
        var left = (image.Width - row.Text.Length * BitmapFont.CellWidth) / 2;
        DrawText(image, row.Text, left, row.Top + (row.Height - BitmapFont.CellHeight) / 2, bold: true, scale: 1);
    }

    private static void DrawLogo(ReceiptImage image, byte[]? pbm, int top)
    {
        if (pbm is null || !Pbm.TryParse(pbm, out var logo, out _) || logo is null)
        {
            return;
        }

        var stride = (logo.Width + 7) / 8;
        for (var y = 0; y < logo.Height; y++)
        {
            for (var x = 0; x < logo.Width; x++)
            {
                if ((logo.Data[y * stride + x / 8] & (0x80 >> (x % 8))) != 0)
                {
                    image.Set(x, top + y);
                }
            }
        }
    }
}
