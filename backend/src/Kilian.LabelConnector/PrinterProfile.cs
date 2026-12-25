namespace Kilian.LabelConnector;

/// <summary>
/// The printer profile, section <c>Printer</c> of <c>appsettings.json</c>. <see cref="Model"/> (<c>LW450</c> or <c>TSP143</c>) selects
/// the encoder and the job kind the installation accepts. The placement values belong to the LW450 and are set by the printer spike
/// (quickstart, research R5).
/// </summary>
public sealed class PrinterProfile
{
    /// <summary>The DYMO LabelWriter 450: prints <c>labels</c> jobs.</summary>
    public const string Lw450 = "LW450";

    /// <summary>The Star TSP143: prints <c>receipt</c> jobs.</summary>
    public const string Tsp143 = "TSP143";

    public string Model { get; set; } = Lw450;

    public int Dpi { get; set; } = 300;

    /// <summary>Horizontal dot offset of the label start.</summary>
    public int DotTab { get; set; }

    /// <summary>Blank raster lines before each label's image.</summary>
    public int TopOffsetLines { get; set; }

    /// <summary>Label length in raster lines (pitch).</summary>
    public int LabelLines { get; set; } = 300;

    /// <summary>
    /// The widest label the head can take: the LW450 prints 56 bytes = 448 dots per line, 448 / 300 inch, about 37.9 mm. The
    /// S0929120 label (25.4 mm = 300 dots = 38 bytes) fits.
    /// </summary>
    public double MaxLabelWidthMm { get; set; } = 448 * 25.4 / 300;
}
