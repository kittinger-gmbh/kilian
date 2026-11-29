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

    /// <summary>
    /// Seconds a payment may take before KILIAN terminates it (research R10; default 60). Honoured <b>only with test auth on</b> (the E2E
    /// suite sets 5); in production the value is fixed at 60 and a configured value is ignored with a startup warning.
    /// </summary>
    public int? TimeoutSeconds { get; set; }
}

/// <summary>The deadline length in effect, resolved once from <see cref="CardPaymentsOptions.TimeoutSeconds"/> and the test-auth switch (research R10).</summary>
/// <param name="Timeout">How long a payment may take: 60 s, or the configured value with test auth on.</param>
/// <param name="ConfiguredValueIgnored">A <c>CardPayments:TimeoutSeconds</c> was configured outside test auth and is not used.</param>
public sealed record CardPaymentTiming(TimeSpan Timeout, bool ConfiguredValueIgnored)
{
    /// <summary>The fixed production deadline.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Resolves the timing: the configured seconds count only when <paramref name="testAuthEnabled"/> and positive.</summary>
    public static CardPaymentTiming Resolve(CardPaymentsOptions options, bool testAuthEnabled) =>
        testAuthEnabled && options.TimeoutSeconds is > 0
            ? new CardPaymentTiming(TimeSpan.FromSeconds(options.TimeoutSeconds.Value), false)
            : new CardPaymentTiming(DefaultTimeout, !testAuthEnabled && options.TimeoutSeconds is not null);
}
