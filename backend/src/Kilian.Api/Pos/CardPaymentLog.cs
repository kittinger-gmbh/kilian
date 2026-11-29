using Microsoft.Extensions.Logging;

namespace Kilian.Api.Pos;

/// <summary>Structured log lines of the card payments (research R14). Never the PIN, a key, card data or SumUp free text above Debug.</summary>
internal static partial class CardPaymentLog
{
    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "CardPaymentStarted {CardPaymentId} {RegisterId} {TerminalId} {Amount} {Status} {DurationMs}")]
    public static partial void Started(ILogger logger, Guid cardPaymentId, Guid registerId, Guid? terminalId, decimal amount, string status, long durationMs);

    [LoggerMessage(EventId = 21, Level = LogLevel.Information, Message = "CardPaymentSettled {CardPaymentId} {RegisterId} {TerminalId} {Amount} {Status} {DurationMs}")]
    public static partial void Settled(ILogger logger, Guid cardPaymentId, Guid registerId, Guid? terminalId, decimal amount, string status, long durationMs);

    [LoggerMessage(EventId = 22, Level = LogLevel.Warning, Message = "CardPaymentAmountMismatch {CardPaymentId} {Expected} {Reported}")]
    public static partial void AmountMismatch(ILogger logger, Guid cardPaymentId, decimal expected, decimal reported);

    [LoggerMessage(EventId = 23, Level = LogLevel.Error, Message = "CardPaymentSettleFailed {CardPaymentId} {RegisterId} {Code}")]
    public static partial void SettleFailed(ILogger logger, Guid cardPaymentId, Guid registerId, string code);

    [LoggerMessage(EventId = 24, Level = LogLevel.Warning, Message = "CardPaymentLookupFailed {CardPaymentId} {Operation} {Code}")]
    public static partial void LookupFailed(ILogger logger, Guid cardPaymentId, string operation, string code);

    [LoggerMessage(EventId = 25, Level = LogLevel.Debug, Message = "CardPaymentDeclined {CardPaymentId} {Reason}")]
    public static partial void Declined(ILogger logger, Guid cardPaymentId, string? reason);

    [LoggerMessage(EventId = 27, Level = LogLevel.Warning, Message = "CardPaymentTimingOut {CardPaymentId} {RegisterId} {TerminalId}")]
    public static partial void TimingOut(ILogger logger, Guid cardPaymentId, Guid registerId, Guid? terminalId);

    [LoggerMessage(EventId = 28, Level = LogLevel.Warning, Message = "CardPaymentUnclear {CardPaymentId} {RegisterId} {TerminalId} {Amount}")]
    public static partial void Unclear(ILogger logger, Guid cardPaymentId, Guid registerId, Guid? terminalId, decimal amount);

    [LoggerMessage(EventId = 29, Level = LogLevel.Information, Message = "CardPaymentAbortRequested {CardPaymentId} {RegisterId}")]
    public static partial void AbortRequested(ILogger logger, Guid cardPaymentId, Guid registerId);

    [LoggerMessage(EventId = 30, Level = LogLevel.Warning, Message = "CardPaymentResolvedFailed {CardPaymentId} {RegisterId} {ResolvedById}")]
    public static partial void ResolvedFailed(ILogger logger, Guid cardPaymentId, Guid registerId, Guid resolvedById);

    [LoggerMessage(EventId = 31, Level = LogLevel.Warning, Message = "CardPaymentTimeoutSecondsIgnored {ConfiguredSeconds}: the timeout is fixed at 60 s outside test auth")]
    public static partial void TimeoutIgnored(ILogger logger, int? configuredSeconds);

    [LoggerMessage(EventId = 26, Level = LogLevel.Error, Message = "CardPaymentSweepFailed {CardPaymentId}")]
    public static partial void SweepFailed(ILogger logger, Exception exception, Guid cardPaymentId);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "CardRefund {RefundId} {Outcome} {Code}")]
    public static partial void Refund(ILogger logger, Guid refundId, string outcome, string code);
}
