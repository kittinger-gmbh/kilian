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

    [LoggerMessage(EventId = 26, Level = LogLevel.Error, Message = "CardPaymentSweepFailed {CardPaymentId}")]
    public static partial void SweepFailed(ILogger logger, Exception exception, Guid cardPaymentId);
}
