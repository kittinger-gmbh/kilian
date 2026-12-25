namespace Kilian.Api.Fiscal;

/// <summary>What the last call to the fiskaltrust cloud cashbox showed. Stored as <c>tinyint</c>.</summary>
public enum FiscalConnectionOutcome : byte
{
    Ok = 0,
    Unreachable = 1,
    CredentialsRejected = 2,
}

/// <summary>
/// The last echo result of the fiskaltrust cloud cashbox (table <c>FiscalConnectionStates</c>, a single row created by the migration; data-model, research R26).
/// A report, never part of an ETag, and it holds no secret. <see cref="Outcome"/> is <c>null</c> while the connection was never checked.
/// </summary>
public sealed class FiscalConnectionState
{
    public const byte SingleId = 1;

    public byte Id { get; set; } = SingleId;

    public DateTimeOffset? LastEchoAt { get; set; }

    public FiscalConnectionOutcome? Outcome { get; set; }

    /// <summary>The HTTP status of the last call, <c>0</c> or <c>null</c> when there was none.</summary>
    public short? HttpStatus { get; set; }

    /// <summary>The duration of the last call in milliseconds (diagnostics).</summary>
    public int? DurationMs { get; set; }
}
