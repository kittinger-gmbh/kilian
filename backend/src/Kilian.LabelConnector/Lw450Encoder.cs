namespace Kilian.LabelConnector;

/// <summary>
/// Turns a job document into one LabelWriter 450 command stream (research R5, contracts/connector.md "Printer encoding"):
/// header, then per label <c>copies</c> times the top offset, the raster lines and a form feed. Never scales. Plain raster
/// lines only: the contract allows compression "where shorter", but it is optional, and plain lines keep the stream
/// deterministic and simple to review.
/// </summary>
/// <remarks>
/// The command bytes below follow DYMO's LabelWriter 450 Series Technical Reference from memory. They cannot be verified
/// without the printer: the exact bytes (in particular the mode command, the form feed and the blank-line handling) are
/// validated by the printer spike (T076). Until then the byte-exact golden test stays skipped.
/// </remarks>
public sealed class Lw450Encoder
{
    /// <summary>ESC @: reset the printer to its power-on state.</summary>
    private static readonly byte[] CmdReset = [0x1B, 0x40];

    /// <summary>ESC D n: set the number of bytes per raster line (n follows).</summary>
    private const byte CmdBytesPerLine = 0x44;

    /// <summary>ESC B n: set the dot tab, the horizontal start offset in dots (n follows).</summary>
    private const byte CmdDotTab = 0x42;

    /// <summary>ESC L hi lo: set the label length in raster lines (two bytes follow, high byte first).</summary>
    private const byte CmdLabelLength = 0x4C;

    /// <summary>ESC h: 300 x 300 dpi graphics mode (ESC i would select 300 x 600).</summary>
    private static readonly byte[] CmdMode300X300 = [0x1B, 0x68];

    /// <summary>SYN (0x16): one uncompressed raster line follows, as many bytes as set with ESC D.</summary>
    private const byte CmdRasterLine = 0x16;

    /// <summary>ESC E: form feed, ejects the label (ETB, 0x17, would be the short form feed).</summary>
    private static readonly byte[] CmdFormFeed = [0x1B, 0x45];

    private const byte Esc = 0x1B;

    /// <summary>Size of the chunks written to the destination.</summary>
    public const int ChunkSize = 16 * 1024;

    /// <summary>Print head width: 56 bytes per line, 448 dots, about 37.9 mm at 300 dpi.</summary>
    public const int HeadDots = 448;

    private const double MillimetresPerInch = 25.4;

    public Lw450Encoder(PrinterProfile profile) => Profile = profile;

    public PrinterProfile Profile { get; }

    /// <summary>
    /// Checks that the document fits the profile and that every image is a valid PBM of the label's size. Throws
    /// <see cref="LabelFormatMismatchException"/> or <see cref="InvalidDataException"/>; nothing is written.
    /// </summary>
    public void Validate(LabelJobDocument document) => _ = Prepare(document);

    /// <summary>
    /// Writes the stream to <paramref name="destination"/> in 16 KB chunks. A document whose format does not fit the profile
    /// (dpi, or a label wider than the head) throws <see cref="LabelFormatMismatchException"/> before any byte is written.
    /// </summary>
    public void Encode(LabelJobDocument document, Stream destination)
    {
        var images = Prepare(document);
        var rowBytes = images.Count == 0 ? 0 : images[0].RowBytes;
        var writer = new ChunkWriter(destination);

        writer.Write(CmdReset);
        writer.Write([Esc, CmdBytesPerLine, (byte)rowBytes]);
        writer.Write([Esc, CmdDotTab, (byte)Profile.DotTab]);
        writer.Write([Esc, CmdLabelLength, (byte)(Profile.LabelLines >> 8), (byte)(Profile.LabelLines & 0xFF)]);
        writer.Write(CmdMode300X300);

        var blankLine = new byte[1 + rowBytes];
        blankLine[0] = CmdRasterLine;

        for (var index = 0; index < document.Labels.Count; index++)
        {
            var image = images[index];
            for (var copy = 0; copy < document.Labels[index].Copies; copy++)
            {
                for (var line = 0; line < Profile.TopOffsetLines; line++)
                {
                    writer.Write(blankLine);
                }

                for (var row = 0; row < image.Height; row++)
                {
                    writer.Write([CmdRasterLine]);
                    writer.Write(image.Rows.AsSpan(row * rowBytes, rowBytes));
                }

                writer.Write(CmdFormFeed);
            }
        }

        writer.Flush();
    }

    private List<PbmImage> Prepare(LabelJobDocument document)
    {
        var format = document.Format ?? throw new InvalidDataException("The labels document has no format.");
        if (Profile.Model != "LW450")
        {
            throw new LabelFormatMismatchException($"Printer model {Profile.Model} is not supported.");
        }

        if (format.Dpi != 300 || Profile.Dpi != 300)
        {
            throw new LabelFormatMismatchException($"The label format is {format.Dpi} dpi and the printer profile {Profile.Dpi} dpi; only 300 dpi is supported.");
        }

        if (format.WidthMm > Profile.MaxLabelWidthMm + 0.01)
        {
            throw new LabelFormatMismatchException($"The label is {format.WidthMm} mm wide; the print head takes {Profile.MaxLabelWidthMm:0.##} mm.");
        }

        var width = (int)Math.Round(format.WidthMm / MillimetresPerInch * format.Dpi);
        var height = (int)Math.Round(format.HeightMm / MillimetresPerInch * format.Dpi);
        if (width < 1 || height < 1 || (width + 7) / 8 > byte.MaxValue)
        {
            throw new LabelFormatMismatchException($"The label size {format.WidthMm} x {format.HeightMm} mm is not plausible.");
        }

        if (Profile.DotTab + width > HeadDots || Profile.DotTab is < 0 or > byte.MaxValue)
        {
            throw new LabelFormatMismatchException($"DotTab {Profile.DotTab} and a label of {width} dots do not fit the {HeadDots}-dot print head.");
        }

        if (Profile.LabelLines is < 1 or > ushort.MaxValue || Profile.TopOffsetLines < 0)
        {
            throw new LabelFormatMismatchException("LabelLines or TopOffsetLines of the printer profile is out of range.");
        }

        var images = new List<PbmImage>(document.Labels.Count);
        foreach (var entry in document.Labels)
        {
            images.Add(Pbm.Parse(entry.Image, width, height));
        }

        return images;
    }

    /// <summary>Collects bytes and writes them to the destination in <see cref="ChunkSize"/> chunks.</summary>
    private sealed class ChunkWriter(Stream destination)
    {
        private readonly byte[] _buffer = new byte[ChunkSize];
        private int _length;

        public void Write(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                var count = Math.Min(data.Length, _buffer.Length - _length);
                data[..count].CopyTo(_buffer.AsSpan(_length));
                _length += count;
                data = data[count..];
                if (_length == _buffer.Length)
                {
                    Flush();
                }
            }
        }

        public void Flush()
        {
            if (_length > 0)
            {
                destination.Write(_buffer, 0, _length);
                _length = 0;
            }
        }
    }
}
