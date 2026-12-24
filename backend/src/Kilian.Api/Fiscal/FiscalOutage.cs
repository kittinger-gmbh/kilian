namespace Kilian.Api.Fiscal;

/// <summary>The kind of a fiscal outage. Stored as <c>tinyint</c>.</summary>
public enum FiscalOutageKind : byte
{
    DeviceFailed = 1,
    MiddlewareUnreachable = 2,
}

/// <summary>A period in which a register could not sign (table <c>FiscalOutages</c>). At most one open outage per register.</summary>
public sealed class FiscalOutage
{
    public const int CauseMaxLength = 200;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid RegisterId { get; set; }

    public FiscalOutageKind Kind { get; set; }

    /// <summary>Time of the first affected transaction.</summary>
    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>The null receipt that ended the outage.</summary>
    public Guid? EndedByTransactionId { get; set; }

    public int AffectedCount { get; set; }

    public string? Cause { get; set; }

    /// <summary>The stamp "Ausfall an FinanzOnline gemeldet".</summary>
    public DateTimeOffset? ReportedAt { get; set; }

    public Guid? ReportedById { get; set; }

    public string? ReportedByName { get; set; }
}
