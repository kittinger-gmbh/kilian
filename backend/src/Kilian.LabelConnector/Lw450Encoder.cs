namespace Kilian.LabelConnector;

/// <summary>
/// Turns a job document into one LabelWriter 450 command stream (research R5, contracts/connector.md "Printer encoding"):
/// header, then per label <c>copies</c> times the top offset, the raster lines and a form feed. Never scales.
/// STUB: the body is T045.
/// </summary>
public sealed class Lw450Encoder
{
    public Lw450Encoder(PrinterProfile profile) => Profile = profile;

    public PrinterProfile Profile { get; }

    /// <summary>
    /// Writes the stream to <paramref name="destination"/> in 16 KB chunks. A document whose format does not fit the profile
    /// (dpi, or a label wider than the head) throws <see cref="LabelFormatMismatchException"/> before any byte is written.
    /// </summary>
    public void Encode(LabelJobDocument document, Stream destination) =>
        throw new NotImplementedException("T045: Lw450Encoder.Encode is not implemented yet.");
}
