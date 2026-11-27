using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Printers;

/// <summary>The tracked attributes of a printer at one moment, with names instead of ids (feature 011, <c>HistoryEntityType.Printer</c>).</summary>
public sealed record PrinterSnapshot(string Name, string Model, bool IsDefault);

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per printer event from the shared <see cref="HistoryChange"/> helper. Fields:
/// <c>name</c>, <c>model</c>, <c>isDefault</c>. The certificate and queue events are added by their own tasks.
/// </summary>
public static class PrinterHistory
{
    public static IReadOnlyList<HistoryChange> Created(PrinterSnapshot printer) => HistoryChange.Created(Snapshot(printer));

    /// <summary>The changed fields; empty when nothing changed (then no history entry is written).</summary>
    public static IReadOnlyList<HistoryChange> Changed(PrinterSnapshot before, PrinterSnapshot after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after));

    /// <summary>
    /// The <c>certificate</c> field of a certificate upload or removal: the expiry as ISO 8601 date-time (UTC offset kept), or <c>null</c>
    /// when there is no certificate.
    /// </summary>
    public static IReadOnlyList<HistoryChange> CertificateChanged(DateTimeOffset? before, DateTimeOffset? after) =>
        HistoryChange.Changed([("certificate", ExpiryValue(before))], [("certificate", ExpiryValue(after))]);

    private static JsonNode? ExpiryValue(DateTimeOffset? notAfter) =>
        notAfter is { } value ? JsonValue.Create(value.ToString("O", System.Globalization.CultureInfo.InvariantCulture)) : null;

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(PrinterSnapshot printer) =>
    [
        ("name", JsonValue.Create(printer.Name)),
        ("model", JsonValue.Create(printer.Model)),
        ("isDefault", JsonValue.Create(printer.IsDefault)),
    ];
}
