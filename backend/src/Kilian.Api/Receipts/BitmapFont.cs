using System.Globalization;
using System.Reflection;

namespace Kilian.Api.Receipts;

/// <summary>
/// The embedded Spleen 12x24 font (BDF, BSD-2). Every glyph is a 12 x 24 cell; a code point the font does not have draws as <c>?</c>.
/// </summary>
public sealed class BitmapFont
{
    public const int CellWidth = 12;
    public const int CellHeight = 24;
    private const string ResourceName = "Kilian.Api.Receipts.Fonts.spleen-12x24.bdf";

    private static readonly Lazy<BitmapFont> Default = new(LoadEmbedded);

    private readonly Dictionary<int, bool[]> _glyphs;

    private BitmapFont(Dictionary<int, bool[]> glyphs) => _glyphs = glyphs;

    public static BitmapFont Spleen => Default.Value;

    /// <summary>The 12 x 24 cell of the code point, row by row, true = ink; <c>?</c> when the font has no such glyph.</summary>
    public bool[] Glyph(int codePoint) => _glyphs.TryGetValue(codePoint, out var cell) ? cell : _glyphs['?'];

    /// <summary>Parses a BDF file; every glyph is placed in a cell of the font's bounding box.</summary>
    public static BitmapFont Parse(TextReader reader)
    {
        var glyphs = new Dictionary<int, bool[]>();
        var ascent = 19;
        int encoding = -1, width = 0, height = 0, xOffset = 0, yOffset = 0;
        List<string>? bitmap = null;

        while (reader.ReadLine() is { } line)
        {
            if (bitmap is not null)
            {
                if (line == "ENDCHAR")
                {
                    if (encoding >= 0)
                    {
                        glyphs[encoding] = Place(bitmap, width, height, xOffset, yOffset, ascent);
                    }

                    bitmap = null;
                }
                else
                {
                    bitmap.Add(line.Trim());
                }

                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                continue;
            }

            switch (parts[0])
            {
                case "FONT_ASCENT":
                    ascent = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "STARTCHAR":
                    encoding = -1;
                    break;
                case "ENCODING":
                    encoding = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "BBX":
                    width = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    height = int.Parse(parts[2], CultureInfo.InvariantCulture);
                    xOffset = int.Parse(parts[3], CultureInfo.InvariantCulture);
                    yOffset = int.Parse(parts[4], CultureInfo.InvariantCulture);
                    break;
                case "BITMAP":
                    bitmap = [];
                    break;
            }
        }

        if (!glyphs.ContainsKey('?'))
        {
            throw new InvalidDataException("The font has no '?' glyph.");
        }

        return new BitmapFont(glyphs);
    }

    private static bool[] Place(List<string> bitmap, int width, int height, int xOffset, int yOffset, int ascent)
    {
        var cell = new bool[CellWidth * CellHeight];
        var top = ascent - (yOffset + height);
        for (var row = 0; row < height && row < bitmap.Count; row++)
        {
            var bits = Convert.ToUInt64(bitmap[row], 16);
            var digits = bitmap[row].Length * 4;
            for (var col = 0; col < width; col++)
            {
                if (((bits >> (digits - 1 - col)) & 1) == 0)
                {
                    continue;
                }

                var x = xOffset + col;
                var y = top + row;
                if (x >= 0 && x < CellWidth && y >= 0 && y < CellHeight)
                {
                    cell[y * CellWidth + x] = true;
                }
            }
        }

        return cell;
    }

    private static BitmapFont LoadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded font {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader);
    }
}
