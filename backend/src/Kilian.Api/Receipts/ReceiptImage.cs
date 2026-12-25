using System.Text;

namespace Kilian.Api.Receipts;

/// <summary>A 1-bit image, true = black.</summary>
public sealed class ReceiptImage
{
    private readonly byte[] _rows;
    private readonly int _stride;

    public ReceiptImage(int width, int height)
    {
        Width = width;
        Height = height;
        _stride = (width + 7) / 8;
        _rows = new byte[_stride * height];
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>True when the pixel is black; outside the image it is false.</summary>
    public bool Get(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && (_rows[y * _stride + x / 8] & (0x80 >> (x % 8))) != 0;

    public void Set(int x, int y)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height)
        {
            _rows[y * _stride + x / 8] |= (byte)(0x80 >> (x % 8));
        }
    }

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

    /// <summary>Binary PBM (<c>P4</c>): the ASCII header and one bit per pixel, rows padded to whole bytes.</summary>
    public byte[] ToPbm()
    {
        var header = Encoding.ASCII.GetBytes($"P4\n{Width} {Height}\n");
        var pbm = new byte[header.Length + _rows.Length];
        header.CopyTo(pbm, 0);
        _rows.CopyTo(pbm, header.Length);
        return pbm;
    }
}
