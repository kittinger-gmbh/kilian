using System.Text;

namespace Kilian.Api.Labels;

/// <summary>A 1-bit label image, written as binary PBM (<c>P4</c>) (research R4). Pixels outside the image are ignored when set.</summary>
public sealed class LabelImage
{
    private readonly byte[] _rows;
    private readonly int _stride;

    public LabelImage(int width, int height)
    {
        Width = width;
        Height = height;
        _stride = (width + 7) / 8;
        _rows = new byte[_stride * height];
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>True when the pixel is black.</summary>
    public bool Get(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && (_rows[y * _stride + x / 8] & (0x80 >> (x % 8))) != 0;

    public void Set(int x, int y, bool black = true)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
        {
            return;
        }

        var index = y * _stride + x / 8;
        var mask = (byte)(0x80 >> (x % 8));
        _rows[index] = black ? (byte)(_rows[index] | mask) : (byte)(_rows[index] & ~mask);
    }

    /// <summary>Fills the rectangle with black.</summary>
    public void FillRect(int x, int y, int width, int height)
    {
        for (var yy = y; yy < y + height; yy++)
        {
            for (var xx = x; xx < x + width; xx++)
            {
                Set(xx, yy);
            }
        }
    }

    /// <summary>Draws a glyph bitmap (rows of whole bytes, most significant bit left, 1 is ink) with its top left corner at (x, y).</summary>
    public void DrawBitmap(int x, int y, int width, byte[] rows)
    {
        var stride = (width + 7) / 8;
        for (var row = 0; row < rows.Length / stride; row++)
        {
            for (var col = 0; col < width; col++)
            {
                if ((rows[row * stride + col / 8] & (0x80 >> (col % 8))) != 0)
                {
                    Set(x + col, y + row);
                }
            }
        }
    }

    /// <summary>Binary PBM (<c>P4</c>) bytes: the ASCII header and one bit per pixel, 1 is black, rows padded to whole bytes.</summary>
    public byte[] ToPbm()
    {
        var header = Encoding.ASCII.GetBytes($"P4\n{Width} {Height}\n");
        var pbm = new byte[header.Length + _rows.Length];
        header.CopyTo(pbm, 0);
        _rows.CopyTo(pbm, header.Length);
        return pbm;
    }
}
