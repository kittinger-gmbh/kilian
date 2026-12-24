namespace Kilian.Api.Pos;

/// <summary>Status of a card payment. Stored as <c>tinyint</c>; append only (data-model.md "State machine").</summary>
public enum CardPaymentStatus : byte
{
    /// <summary>Row inserted, the SumUp checkout was not answered yet.</summary>
    Starting = 1,

    /// <summary>SumUp accepted the checkout.</summary>
    Running = 2,

    /// <summary>The deadline passed; terminate was sent; waiting up to 20 s for the final status.</summary>
    TimingOut = 3,

    /// <summary>No final status after the timeout window; checked every 30 s.</summary>
    Unclear = 4,

    /// <summary>SumUp reported <c>successful</c>; the sale is recorded.</summary>
    Succeeded = 5,

    /// <summary>Declined, PIN, card removed, or the checkout was refused.</summary>
    Failed = 6,

    /// <summary>Failed or cancelled after "Zahlung abbrechen".</summary>
    Aborted = 7,

    /// <summary>Failed or cancelled after the 60 s timeout.</summary>
    TimedOut = 8,

    /// <summary>An <see cref="Unclear"/> payment resolved by an Admin as failed.</summary>
    ResolvedFailed = 9,
}

/// <summary>The last reader state reported while a payment runs. Stored as <c>tinyint</c>.</summary>
public enum CardPaymentProgress : byte
{
    WaitingForCard = 1,
    WaitingForPin = 2,
    WaitingForSignature = 3,
    Processing = 4,
}

/// <summary>What happened to a card payment; input of <see cref="CardPaymentStateMachine.Next"/>.</summary>
public enum CardPaymentEvent
{
    /// <summary>SumUp accepted the checkout.</summary>
    Created,

    /// <summary>SumUp refused the checkout.</summary>
    CreateRefused,

    /// <summary>SumUp reported <c>successful</c>.</summary>
    Successful,

    /// <summary>SumUp reported <c>failed</c>.</summary>
    Failed,

    /// <summary>SumUp reported <c>cancelled</c>.</summary>
    Cancelled,

    /// <summary>The 60 s deadline passed.</summary>
    DeadlinePassed,

    /// <summary>The 20 s window after the timeout elapsed without a final status.</summary>
    WindowElapsed,

    /// <summary>An Admin resolved the payment as failed.</summary>
    AdminResolve,
}

/// <summary>
/// One attempt to charge an amount for one pending sale (FR-031). Table <c>CardPayments</c>. Not a register transaction and without a number.
/// Every status change is a status-guarded update, first writer wins (research R9).
/// </summary>
public sealed class CardPayment
{
    public const int TerminalNameMaxLength = 60;

    /// <summary>Server UUIDv7; also the SumUp reference of the checkout.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid RegisterId { get; set; }

    /// <summary>The terminal; <c>null</c> after it was deleted (<see cref="TerminalName"/> remains).</summary>
    public Guid? TerminalId { get; set; }

    /// <summary>Copied at start.</summary>
    public string TerminalName { get; set; } = "";

    /// <summary>The client's sale id (010 R6); unique; becomes the transaction id on success.</summary>
    public Guid SaleId { get; set; }

    /// <summary>
    /// The business day that was open at start; the sale is recorded on it. <c>null</c> when none was open: a start never begins a day (a refused
    /// payment would leave one behind), so the settled sale begins or uses today's day.
    /// </summary>
    public Guid? DayId { get; set; }

    /// <summary>JSON of the validated sale input plus the cash part and the amount given; at most 64 KB.</summary>
    public string SaleRequest { get; set; } = "";

    /// <summary>The server-computed sale total; greater than 0.</summary>
    public decimal Total { get; set; }

    /// <summary>The cash part; at least 0 and below <see cref="Total"/>.</summary>
    public decimal CashPart { get; set; }

    /// <summary>What the terminal charges: <see cref="Total"/> minus <see cref="CashPart"/>.</summary>
    public decimal Amount { get; set; }

    public CardPaymentStatus Status { get; set; } = CardPaymentStatus.Starting;

    public CardPaymentProgress? Progress { get; set; }

    /// <summary>SumUp <c>checkout_id</c>.</summary>
    public string? CheckoutId { get; set; }

    /// <summary>SumUp <c>client_transaction_id</c>.</summary>
    public string? ClientTransactionId { get; set; }

    /// <summary>SumUp transaction id, needed for refunds.</summary>
    public string? SumUpTransactionId { get; set; }

    /// <summary>SumUp <c>transaction_code</c>, shown in the sale details.</summary>
    public string? TransactionCode { get; set; }

    /// <summary>The card scheme reported by SumUp (for example <c>VISA</c>); at most 20 characters; printed on the receipt.</summary>
    public string? CardType { get; set; }

    /// <summary>The last four digits of the card, exactly four digits when set; printed on the receipt.</summary>
    public string? CardLast4 { get; set; }

    /// <summary>KILIAN failure code (<c>declined</c>, <c>aborted</c>, <c>timedOut</c>, ...).</summary>
    public string? FailureCode { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary><see cref="StartedAt"/> plus 60 s.</summary>
    public DateTimeOffset Deadline { get; set; }

    public DateTimeOffset? AbortRequestedAt { get; set; }

    /// <summary>The last SumUp lookup; throttles polling to one per 2 s.</summary>
    public DateTimeOffset? LastCheckedAt { get; set; }

    /// <summary>Set on every final status.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public Guid StartedById { get; set; }

    public string StartedByName { get; set; } = "";

    public Guid? ResolvedById { get; set; }

    public string? ResolvedByName { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}
