namespace Kilian.Api.Pos;

/// <summary>Options of the card payments, section <c>CardPayments</c>.</summary>
public sealed class CardPaymentsOptions
{
    public const string SectionName = "CardPayments";

    /// <summary>
    /// Seconds between two steps of the <see cref="CardPaymentSweeper"/> (research R4: 5). 0 or less switches the loop off; the integration tests
    /// do that and run <see cref="CardPaymentSweeper.RunOnceAsync"/> themselves.
    /// </summary>
    public int SweepIntervalSeconds { get; set; } = 5;
}
