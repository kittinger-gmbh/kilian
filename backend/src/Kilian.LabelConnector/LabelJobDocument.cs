namespace Kilian.LabelConnector;

/// <summary>The job document KILIAN returns for a fetched job (contracts/connector.md, schema <c>LabelJobDocument</c>).</summary>
public sealed class LabelJobDocument
{
    public required LabelFormat Format { get; init; }

    /// <summary>One entry per article, printed in this order.</summary>
    public required IReadOnlyList<LabelJobEntry> Labels { get; init; }
}

/// <summary>The label format (S0929120): exact size in millimetres and resolution in dots per inch.</summary>
public sealed class LabelFormat
{
    public required double WidthMm { get; init; }

    public required double HeightMm { get; init; }

    public required int Dpi { get; init; }
}

/// <summary>One article's label: its number of copies and its image.</summary>
public sealed class LabelJobEntry
{
    /// <summary>1 to 50.</summary>
    public required int Copies { get; init; }

    /// <summary>Binary PBM (P4), exactly 300 × 300 px, 1 = black. Base64 in the JSON.</summary>
    public required byte[] Image { get; init; }
}

/// <summary>Thrown by the encoder when the document's format does not fit the printer profile. Nothing is written.</summary>
public sealed class LabelFormatMismatchException(string message) : Exception(message);
