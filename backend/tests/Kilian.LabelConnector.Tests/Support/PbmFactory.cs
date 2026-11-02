namespace Kilian.LabelConnector.Tests;

/// <summary>Builds binary PBM (P4) files for the tests: header, then rows packed MSB first, padded to whole bytes.</summary>
internal static class PbmFactory
{
    public static byte[] Create(int width, int height, Func<int, int, bool> isBlack)
    {
        var header = System.Text.Encoding.ASCII.GetBytes($"P4\n{width} {height}\n");
        var rowBytes = (width + 7) / 8;
        var body = new byte[rowBytes * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (isBlack(x, y))
                {
                    body[(y * rowBytes) + (x / 8)] |= (byte)(0x80 >> (x % 8));
                }
            }
        }

        return [.. header, .. body];
    }

    public static byte[] Blank(int width, int height) => Create(width, height, (_, _) => false);
}
