using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kilian.Api.Printers;

/// <summary>The contract's <c>PrinterType</c> (derived from the model, never stored).</summary>
public static class PrinterResponseValues
{
    public const string Label = "label";

    public const string Receipt = "receipt";

    public static string TypeName(PrinterType type) => type == PrinterType.Receipt ? Receipt : Label;

    /// <summary>The contract's <c>PrinterStatus</c> string of an effective status.</summary>
    public static string StatusName(EffectivePrinterStatus status) => status switch
    {
        EffectivePrinterStatus.NotSetUp => "notSetUp",
        EffectivePrinterStatus.NotConnected => "notConnected",
        EffectivePrinterStatus.SwitchedOff => "switchedOff",
        EffectivePrinterStatus.Ready => "ready",
        EffectivePrinterStatus.Paused => "paused",
        EffectivePrinterStatus.NoLabels => "noLabels",
        EffectivePrinterStatus.Error => "error",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown effective status."),
    };
}

/// <summary>
/// The <c>Printer</c> schema of the API contract (list and details). Admin-only properties are omitted for other callers (they are
/// <c>null</c> there and <c>WhenWritingNull</c> leaves them out); for <c>printers.manage</c> <see cref="CertificateNotAfter"/> is set once a
/// certificate exists.
/// </summary>
public sealed record PrinterResponse(
    Guid Id,
    string Name,
    string Model,
    string Type,
    bool IsDefault,
    string Status,
    string? StatusMessage,
    DateTimeOffset? StatusReportedAt,
    bool Available,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CertificateNotAfter);

/// <summary>
/// One entry of a printer's queue (contract <c>PrinterQueueEntry</c>): a job KILIAN handed to the printer. Exactly one of
/// <see cref="LabelCount"/> (a label job) and <see cref="Receipt"/> (a receipt job) is set; the other is left out of the JSON.
/// </summary>
public sealed record PrinterQueueEntry(
    DateTimeOffset HandedOverAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LabelCount,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Receipt = null);

/// <summary>The setup data of a printer, only for <c>printers.manage</c> (research R9). No secret.</summary>
public sealed record PrinterSetup(
    Guid PrinterId,
    string TenantId,
    string ConnectorClientId,
    string KilianScope,
    string KilianBaseUrl,
    string InstallCommand);

/// <summary>The certificate line of a printer, only for <c>printers.manage</c> (contract <c>PrinterCertificate</c>).</summary>
public sealed record PrinterCertificateResponse(string Thumbprint, DateTimeOffset NotAfter, DateTimeOffset UploadedAt);

/// <summary>
/// The <c>PrinterDetails</c> schema: the printer plus its queue and, for <c>printers.manage</c> only, the setup data, the certificate and the
/// last refused connector attempt. The ETag is in the response header, not in the body.
/// </summary>
public sealed record PrinterDetailsResponse(
    Guid Id,
    string Name,
    string Model,
    string Type,
    bool IsDefault,
    string Status,
    string? StatusMessage,
    DateTimeOffset? StatusReportedAt,
    bool Available,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CertificateNotAfter,
    IReadOnlyList<PrinterQueueEntry> Queue,
    int QueueMore,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrinterSetup? Setup,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrinterCertificateResponse? Certificate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RefusedAttemptAt,
    IReadOnlyList<PrinterUsage> UsedBy);

/// <summary>A register that chose the printer as its "Bondrucker" (<c>usedBy</c> of the printer details).</summary>
public sealed record PrinterUsage(Guid Id, string Name);

/// <summary>The JSON of <c>PrinterStates.Queue</c>: camelCase entries, at most 50, read tolerantly (a broken value is an empty queue).</summary>
public static class PrinterQueueJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<PrinterQueueEntry> Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<PrinterQueueEntry>>(json, Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
