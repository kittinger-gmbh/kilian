namespace Kilian.LabelConnector;

/// <summary>
/// The printer profile, section <c>Printer</c> of <c>appsettings.json</c>. <see cref="Model"/> selects the encoder; LW450 is the
/// only one. The placement values are set by the printer spike (quickstart, research R5).
/// </summary>
public sealed class PrinterProfile
{
    public string Model { get; set; } = "LW450";

    public int Dpi { get; set; } = 300;

    /// <summary>Horizontal dot offset of the label start.</summary>
    public int DotTab { get; set; }

    /// <summary>Blank raster lines before each label's image.</summary>
    public int TopOffsetLines { get; set; }

    /// <summary>Label length in raster lines (pitch).</summary>
    public int LabelLines { get; set; } = 300;

    /// <summary>
    /// The widest label the head can take. TODO(T045): confirm against DYMO's LabelWriter 450 reference; 25.4 is a placeholder
    /// so that the S0929120 label fits.
    /// </summary>
    public double MaxLabelWidthMm { get; set; } = 25.4;
}
