namespace Kilian.Api.Labels;

/// <summary>
/// One label print request (table <c>LabelPrintJobs</c>). Operational data, not business data: rows are deleted 24 h after
/// <see cref="CreatedAt"/>, and no screen reads them. <see cref="Id"/> is the client's <c>jobId</c> (idempotency key).
/// </summary>
public sealed class LabelPrintJob
{
    public Guid Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Entra <c>oid</c> of the requester. Personal data, retained at most 24 h, never exposed.</summary>
    public string ActorId { get; set; } = "";

    /// <summary>JSON array of the snapshot, in request order: <c>[{ articleId, ean, price, count }]</c>, at most 500 entries.</summary>
    public string Items { get; set; } = "[]";

    /// <summary>SHA-256 of the canonical request items (<c>articleId</c>, <c>count</c>, in order); detects a reused <c>jobId</c> with other items.</summary>
    public byte[] ItemsHash { get; set; } = [];

    /// <summary>Number of entries, 1–500.</summary>
    public int ArticleCount { get; set; }

    /// <summary>Sum of the counts, 1–25.000.</summary>
    public int LabelCount { get; set; }

    /// <summary>The printer the job is for (feature 011); no foreign key. <c>null</c> only for rows written by the 006 image, purged within 24 h.</summary>
    public Guid? PrinterId { get; set; }

    public LabelPrintStatus Status { get; set; } = LabelPrintStatus.Pending;

    /// <summary>Set with <see cref="LabelPrintStatus.Failed"/>: <c>printerOffline</c>, <c>printerPaused</c>, <c>paperOut</c>, <c>printerError</c> or <c>notReached</c>.</summary>
    public string? Reason { get; set; }

    /// <summary>Set by the transition to <see cref="LabelPrintStatus.Fetched"/>.</summary>
    public DateTimeOffset? FetchedAt { get; set; }

    /// <summary>Set by the transition to <see cref="LabelPrintStatus.Sent"/>, <see cref="LabelPrintStatus.Failed"/> or <see cref="LabelPrintStatus.Expired"/>.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>The state of a label print job. Values are appended to, never renumbered (stored as <c>tinyint</c>).</summary>
public enum LabelPrintStatus : byte
{
    Pending = 0,
    Fetched = 1,
    Sent = 2,
    Failed = 3,
    Expired = 4,
}
