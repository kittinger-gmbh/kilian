namespace Kilian.Api.Pos;

/// <summary>Kind of a register transaction. Stored as <c>tinyint</c>.</summary>
public enum TransactionKind : byte
{
    Sale = 1,
    Cancellation = 2,
    Deposit = 3,
    Withdrawal = 4,

    /// <summary>Startbeleg (feature 012): no business day, amount 0.</summary>
    Start = 5,

    /// <summary>Nullbeleg.</summary>
    Null = 6,

    /// <summary>Monatsbeleg.</summary>
    Monthly = 7,

    /// <summary>Jahresbeleg.</summary>
    Yearly = 8,

    /// <summary>Schlussbeleg.</summary>
    Stop = 9,
}

/// <summary>How a transaction discount is entered. Stored as <c>tinyint</c>.</summary>
public enum DiscountKind : byte
{
    /// <summary>Euros.</summary>
    Amount = 1,

    /// <summary>Percent of the subtotal.</summary>
    Percent = 2,
}

/// <summary>How a sale is paid. Stored as <c>tinyint</c>.</summary>
public enum PaymentMethod : byte
{
    Cash = 1,

    /// <summary>Paid entirely by card (feature 013).</summary>
    Card = 2,

    /// <summary>A cash part and a card part (feature 013).</summary>
    CashAndCard = 3,
}

/// <summary>
/// One entry of a register's journal: sale, cancellation, deposit or withdrawal (research R4). Table <c>RegisterTransactions</c>. Immutable:
/// nothing updates or deletes it through the API. The nullable columns depend on <see cref="Kind"/> (database <c>CHECK</c>s).
/// </summary>
public sealed class RegisterTransaction
{
    /// <summary>Client-generated identifier (UUIDv7) for every kind; it makes a repeated request idempotent (research R6).</summary>
    public Guid Id { get; set; }

    public Guid RegisterId { get; set; }

    /// <summary>One numbering sequence per register: <c>LastNumber + 1</c> under the state lock; unique per register.</summary>
    public int Number { get; set; }

    public TransactionKind Kind { get; set; }

    /// <summary>The business day; <c>null</c> exactly for the special receipts (kinds 5 to 9).</summary>
    public Guid? DayId { get; set; }

    /// <summary>Server time of the recording.</summary>
    public DateTimeOffset RecordedAt { get; set; }

    public Guid RecordedById { get; set; }

    public string RecordedByName { get; set; } = "";

    /// <summary>Signed effect on the cash balance: the cash part of a sale, the negated cash part of a cancellation, +deposit, -withdrawal.</summary>
    public decimal Amount { get; set; }

    /// <summary>The balance after this transaction; never below 0,00.</summary>
    public decimal BalanceAfter { get; set; }

    /// <summary>Sales and cancellations: the sum of the line totals before the transaction discount.</summary>
    public decimal? Subtotal { get; set; }

    public DiscountKind? DiscountKind { get; set; }

    /// <summary>The entered discount: euros or percent, depending on <see cref="DiscountKind"/>.</summary>
    public decimal? DiscountValue { get; set; }

    /// <summary>The discount in euros the transaction discount resulted in.</summary>
    public decimal? DiscountAmount { get; set; }

    /// <summary>Sales and cancellations: <see cref="Amount"/> plus <see cref="CardAmount"/>.</summary>
    public decimal? Total { get; set; }

    public PaymentMethod? PaymentMethod { get; set; }

    /// <summary>Sale: the card part (greater than 0); cancellation: the negated card part; otherwise <c>null</c> (feature 013).</summary>
    public decimal? CardAmount { get; set; }

    /// <summary>Sales with a card part: the card payment that paid it (unique).</summary>
    public Guid? CardPaymentId { get; set; }

    /// <summary>Cancellations with a card part: the card refund (unique).</summary>
    public Guid? CardRefundId { get; set; }

    /// <summary>The amount handed over, only when one was entered.</summary>
    public decimal? Given { get; set; }

    /// <summary>The change returned, only when <see cref="Given"/> was entered.</summary>
    public decimal? Change { get; set; }

    /// <summary>Sales and cancellations: the turnover total after this transaction (FR-033).</summary>
    public decimal? TurnoverAfter { get; set; }

    /// <summary>For a cancellation: the sale it cancels. Unique among all transactions (a sale is cancelled at most once, FR-030d).</summary>
    public Guid? CancelsTransactionId { get; set; }

    /// <summary>Sales and cancellations: the stock movement written with the transaction.</summary>
    public Guid? StockMovementId { get; set; }

    /// <summary>Deposits and withdrawals: the trimmed reason, 1 to 200 characters.</summary>
    public string? Reason { get; set; }

    /// <summary>Sales and cancellations with a linked customer (feature 015): the customer, the snapshot of the level at link time.</summary>
    public Guid? CustomerId { get; set; }

    /// <summary>Snapshot of the customer's discount level name at link time.</summary>
    public string? CustomerDiscountLevelName { get; set; }

    /// <summary>Snapshot of the customer's discount level percent at link time.</summary>
    public decimal? CustomerDiscountPercent { get; set; }

    /// <summary>The sum of the lines' customer-default discounts, positive as stored.</summary>
    public decimal? CustomerDiscountAmount { get; set; }
}
