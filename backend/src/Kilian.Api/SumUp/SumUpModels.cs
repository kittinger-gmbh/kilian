namespace Kilian.Api.SumUp;

/// <summary>A paired reader as SumUp reports it after pairing.</summary>
/// <param name="Id">The reader id (<c>rdr_…</c>).</param>
/// <param name="DeviceIdentifier">The device serial, shown to Admins.</param>
/// <param name="DeviceModel">The device model: <c>solo</c> or <c>virtual-solo</c>.</param>
public sealed record SumUpReader(string Id, string? DeviceIdentifier, string? DeviceModel);

/// <summary>The reader status: <c>ONLINE</c> or <c>OFFLINE</c>, the current reader state and firmware.</summary>
public sealed record ReaderStatus(string Status, string? State, string? FirmwareVersion, decimal? BatteryLevel, string? ConnectionType, DateTimeOffset? LastActivity);

/// <summary>The input of a checkout: the amount in euros (converted to minor units by the client), the description and the sale reference.</summary>
/// <param name="Cents">The amount in cents (<see cref="MinorUnits.ToCents"/>).</param>
/// <param name="Description">The checkout description (<c>KILIAN {register} #{cardPaymentId}</c>).</param>
/// <param name="ForeignTransactionId">The KILIAN card payment id, sent as <c>affiliate.foreign_transaction_id</c>.</param>
public sealed record CheckoutRequest(long Cents, string Description, string ForeignTransactionId);

/// <summary>A checkout SumUp accepted.</summary>
public sealed record SumUpCheckout(string CheckoutId, string? ClientTransactionId);

/// <summary>The status of a checkout as SumUp reports it.</summary>
public enum SumUpCheckoutStatus
{
    Pending,
    Successful,
    Failed,
    Cancelled,
}

/// <summary>
/// A checkout's status with the free-text failure reason (logged only, never shown, research R11) and the total SumUp reports for it in euros
/// (<c>null</c> when the answer carries none); settling compares the total with the amount that was requested (FR-029).
/// </summary>
public sealed record SumUpCheckoutState(SumUpCheckoutStatus Status, string? PaymentFailureReason, decimal? TotalAmount = null);

/// <summary>
/// A transaction looked up by its client transaction id (the transaction code is shown in sale details). <paramref name="CardType"/> and
/// <paramref name="CardLast4"/> are <c>card.type</c> (for example <c>VISA</c>, at most 20 characters) and <c>card.last_4_digits</c> (exactly four
/// digits) for the receipt (feature 012, research R22); <c>null</c> when SumUp reports none or anything else. Never logged.
/// </summary>
public sealed record SumUpTransaction(string Id, string? TransactionCode, string Status, decimal Amount, DateTimeOffset? Timestamp, string? CardType = null, string? CardLast4 = null);
