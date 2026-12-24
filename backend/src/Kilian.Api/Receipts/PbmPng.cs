using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Kilian.Api.Receipts;

/// <summary>
/// Converts a binary PBM (<c>P4</c>, 1 = black) to a 1-bit grayscale PNG (0 = black), for the company receipt preview and the E2E fake
/// printer's prints. No limits of the logo upload apply, so it reads receipt pages of any size.
/// </summary>
public static class PbmPng
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>The PNG of the page as a <c>data:image/png;base64,…</c> URL.</summary>
    /// <exception cref="FormatException">The data is not a binary PBM.</exception>
    public static string ToDataUrl(byte[] pbm) => "data:image/png;base64," + Convert.ToBase64String(ToPng(pbm));

    /// <exception cref="FormatException">The data is not a binary PBM.</exception>
    public static byte[] ToPng(byte[] pbm)
    {
        var position = 2;
        if (pbm.Length < 2 || pbm[0] != (byte)'P' || pbm[1] != (byte)'4')
        {
            throw new FormatException("Not a binary PBM (P4).");
        }

        var width = ReadNumber(pbm, ref position);
        var height = ReadNumber(pbm, ref position);
        position++; // the single whitespace byte before the raster
        var stride = (width + 7) / 8;
        if (width <= 0 || height <= 0 || pbm.Length - position < stride * height)
        {
            throw new FormatException("The PBM raster is incomplete.");
        }

        // Every scanline: filter type 0, then the inverted bits (PBM 1 = black, PNG grayscale 0 = black).
        var raw = new byte[(stride + 1) * height];
        for (var row = 0; row < height; row++)
        {
            var target = row * (stride + 1);
            raw[target] = 0;
            for (var column = 0; column < stride; column++)
            {
                raw[target + 1 + column] = (byte)~pbm[position + (row * stride) + column];
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        header[8] = 1; // bit depth
        header[9] = 0; // grayscale
        header[10] = 0; // deflate
        header[11] = 0; // adaptive filtering
        header[12] = 0; // no interlace

        using var png = new MemoryStream();
        png.Write(Signature);
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static int ReadNumber(byte[] data, ref int position)
    {
        while (position < data.Length && IsWhitespace(data[position]))
        {
            position++;
        }

        var value = 0;
        var digits = 0;
        while (position < data.Length && data[position] is >= (byte)'0' and <= (byte)'9')
        {
            value = checked((value * 10) + (data[position] - '0'));
            position++;
            digits++;
        }

        return digits == 0 ? throw new FormatException("The PBM header is incomplete.") : value;
    }

    private static bool IsWhitespace(byte value) => value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);

        var crc = 0xFFFFFFFFu;
        foreach (var value in typeBytes)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        foreach (var value in data)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        BinaryPrimitives.WriteUInt32BigEndian(number, crc ^ 0xFFFFFFFFu);
        output.Write(number);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var bit = 0; bit < 8; bit++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
