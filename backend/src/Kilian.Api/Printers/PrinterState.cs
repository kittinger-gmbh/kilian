namespace Kilian.Api.Printers;

/// <summary>
/// What a printer last reported (table <c>PrinterStates</c>, data-model.md): one row per printer, created with it. Never part of the
/// printer's ETag.
/// </summary>
public sealed class PrinterState
{
    public const int MessageMaxLength = 200;

    public Guid PrinterId { get; set; }

    /// <summary>The reported status; <c>null</c> = never reported.</summary>
    public PrinterReportedStatus? Status { get; set; }

    /// <summary>The printer's message as far as known (with <see cref="PrinterReportedStatus.Error"/>).</summary>
    public string? Message { get; set; }

    /// <summary>Time of the last report.</summary>
    public DateTimeOffset? ReportedAt { get; set; }

    /// <summary>JSON array of queue entries (at most 50); <c>[]</c> initially.</summary>
    public string Queue { get; set; } = "[]";

    /// <summary>Jobs beyond the 50 listed in <see cref="Queue"/>.</summary>
    public int QueueMore { get; set; }

    /// <summary>Last refused assertion naming this printer (FR-011 warning).</summary>
    public DateTimeOffset? RefusedAttemptAt { get; set; }
}
