namespace Kilian.Api.Labels;

/// <summary>
/// A label format (research R4). KILIAN renders for the format only and knows nothing about the printer. <see cref="S0929120"/> is the
/// 25,4 × 25,4 mm label at 300 dpi: 300 × 300 px, one pixel is one dot of the LW450 head.
/// </summary>
public sealed record LabelFormat(double WidthMm, double HeightMm, int Dpi, int WidthPx, int HeightPx, int SafeMarginPx)
{
    /// <summary>Dymo S0929120: 25,4 × 25,4 mm, 300 dpi, 300 × 300 px, safe area 1 mm (12 px) on every side.</summary>
    public static LabelFormat S0929120 { get; } = new(25.4, 25.4, 300, 300, 300, 12);

    /// <summary>The width of the area that may carry ink, in pixels.</summary>
    public int SafeWidthPx => WidthPx - 2 * SafeMarginPx;
}
