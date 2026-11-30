namespace Kilian.Api.Pos;

/// <summary>Status of a card refund. Stored as <c>tinyint</c>.</summary>
public enum CardRefundStatus : byte
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3,
}

/// <summary>The refund of the card part of a cancelled sale. Table <c>CardRefunds</c>; one per sale (unique original transaction).</summary>
public sealed class CardRefund
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid OriginalTransactionId { get; set; }

    /// <summary>The client's cancellation id (010 R6); becomes the cancellation's transaction id.</summary>
    public Guid CancellationId { get; set; }

    /// <summary>The original card part.</summary>
    public Guid CardPaymentId { get; set; }

    /// <summary>The full card part.</summary>
    public decimal Amount { get; set; }

    public CardRefundStatus Status { get; set; } = CardRefundStatus.Pending;

    /// <summary><c>refundNotAllowed</c>, <c>notRefundable</c> or <c>serviceUnavailable</c>.</summary>
    public string? FailureCode { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public Guid RequestedById { get; set; }

    public string RequestedByName { get; set; } = "";
}
