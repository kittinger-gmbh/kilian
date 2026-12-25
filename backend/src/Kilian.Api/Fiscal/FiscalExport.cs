namespace Kilian.Api.Fiscal;

/// <summary>The state of a DEP export. Stored as <c>tinyint</c>.</summary>
public enum FiscalExportStatus : byte
{
    Requested = 0,
    Ready = 1,
    Failed = 2,

    /// <summary>The Admin exported the DEP from the fiskaltrust portal and marked it done (no content).</summary>
    ExternalPortal = 3,
}

/// <summary>A DEP export of a register (table <c>FiscalExports</c>); the content is dropped 7 days after completion.</summary>
public sealed class FiscalExport
{
    public const int FailureReasonMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid RegisterId { get; set; }

    /// <summary>First day, inclusive.</summary>
    public DateOnly From { get; set; }

    /// <summary>Last day, inclusive; at most 400 days after <see cref="From"/>.</summary>
    public DateOnly To { get; set; }

    public FiscalExportStatus Status { get; set; }

    public DateTimeOffset? RequestedAt { get; set; }

    public Guid? RequestedById { get; set; }

    public string? RequestedByName { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Gzip DEP-7 JSON; <c>null</c> after retention.</summary>
    public byte[]? Content { get; set; }

    /// <summary>Uncompressed size, kept after the content is dropped.</summary>
    public long? ContentLength { get; set; }

    public string? FailureReason { get; set; }
}
