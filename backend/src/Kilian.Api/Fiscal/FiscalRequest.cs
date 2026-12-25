namespace Kilian.Api.Fiscal;

/// <summary>How a request was sent to the cloud cashbox. Stored as <c>tinyint</c>.</summary>
public enum FiscalRequestMode : byte
{
    Normal = 1,
    Lookup = 2,
    Late = 3,
}

/// <summary>A request actually sent for a transaction (table <c>FiscalRequests</c>); kept for 7 years as an audit of what was sent.</summary>
public sealed class FiscalRequest
{
    /// <summary>The <c>x-operation-id</c>.</summary>
    public Guid OperationId { get; set; }

    public Guid TransactionId { get; set; }

    public FiscalRequestMode Mode { get; set; }

    /// <summary>The exact JSON sent; never rebuilt.</summary>
    public string Body { get; set; } = "";

    /// <summary>SHA-256 of <see cref="Body"/>.</summary>
    public byte[] BodyHash { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The last hand-out by <c>next</c>; reused within 30 s.</summary>
    public DateTimeOffset? HandedOutAt { get; set; }

    /// <summary>The cloud cashbox status, or 0 for unreachable.</summary>
    public short? HttpStatus { get; set; }

    public string? ResponseBody { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
