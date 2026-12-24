using System.Text.Json.Serialization;

namespace Kilian.LabelConnector;

/// <summary>What a job prints (contracts/connector.md, "Printer installations: changes for the TSP143"): serialized as <c>labels</c> or <c>receipt</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<JobKind>))]
public enum JobKind
{
    /// <summary>Article labels for the LW450. A document without <c>kind</c> is a labels job.</summary>
    [JsonStringEnumMemberName("labels")]
    Labels,

    /// <summary>A receipt for the TSP143.</summary>
    [JsonStringEnumMemberName("receipt")]
    Receipt,
}

/// <summary>The job document KILIAN returns for a fetched job (contracts/connector.md, schema <c>LabelJobDocument</c>).</summary>
public sealed class LabelJobDocument
{
    /// <summary>A missing <c>kind</c> means <see cref="JobKind.Labels"/> (compatibility with feature 011).</summary>
    public JobKind Kind { get; init; } = JobKind.Labels;

    /// <summary>Labels jobs only.</summary>
    public LabelFormat? Format { get; init; }

    /// <summary>Labels jobs only: one entry per article, printed in this order.</summary>
    public IReadOnlyList<LabelJobEntry> Labels { get; init; } = [];

    /// <summary>Receipt jobs only: binary PBM (P4) pages, 576 px wide, printed in order with a cut after each. Base64 in the JSON.</summary>
    public IReadOnlyList<byte[]>? Pages { get; init; }

    /// <summary>Receipt jobs only: the spooler document name, <c>KILIAN &lt;jobId&gt; B &lt;Belegnummer&gt; &lt;Kassa&gt;</c>.</summary>
    public string? DocumentName { get; init; }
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
