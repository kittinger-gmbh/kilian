using Net.Codecrete.QrCodeGenerator;

namespace Kilian.Api.Receipts;

/// <summary>Draws the RKSV string as a QR code: error correction M, modules of 4 dots, quiet zone of 4 modules, centred.</summary>
public static class QrImage
{
    public const int ModuleDots = 4;
    public const int QuietModules = 4;

    /// <summary>The height of the row that holds the code with its quiet zone.</summary>
    public static int RowHeight(string data) => (Encode(data).Size + 2 * QuietModules) * ModuleDots;

    /// <summary>Draws the code into the row starting at <paramref name="top"/>.</summary>
    public static void Draw(ReceiptImage image, string data, int top)
    {
        var qr = Encode(data);
        var left = (image.Width - qr.Size * ModuleDots) / 2;
        for (var y = 0; y < qr.Size; y++)
        {
            for (var x = 0; x < qr.Size; x++)
            {
                if (qr.GetModule(x, y))
                {
                    image.FillRect(left + x * ModuleDots, top + (QuietModules + y) * ModuleDots, ModuleDots, ModuleDots);
                }
            }
        }
    }

    private static QrCode Encode(string data) => QrCode.EncodeText(data, QrCode.Ecc.Medium);
}
