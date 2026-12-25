using Microsoft.Extensions.Logging;

namespace Kilian.Api.Pos;

/// <summary>
/// The structured log lines of the point of sale (plan, constitution III): ids, numbers, kinds, line counts and refusal codes. Never article
/// names, EANs, individual customers' amounts or the names of people beyond the recording user's id.
/// </summary>
internal static partial class PosLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "RegisterTransaction {RegisterId} {Number} {Kind}")]
    public static partial void Transaction(ILogger logger, Guid registerId, int number, TransactionKind kind);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "RegisterTransaction {TransactionId} LineCount {LineCount}")]
    public static partial void LineCount(ILogger logger, Guid transactionId, int lineCount);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "RegisterTransaction {RegisterId} refused, {Code}")]
    public static partial void Refused(ILogger logger, Guid registerId, string code);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "RegisterDay {RegisterId} {Date} closed")]
    public static partial void DayClosed(ILogger logger, Guid registerId, DateOnly date);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "RegisterDay {RegisterId} {Date} reopened")]
    public static partial void DayReopened(ILogger logger, Guid registerId, DateOnly date);

    [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "SaleRecorded {RegisterId} {Number} CustomerLinked={CustomerLinked}")]
    public static partial void SaleRecorded(ILogger logger, Guid registerId, int number, bool customerLinked);

    [LoggerMessage(EventId = 6, Level = LogLevel.Warning, Message = "RegisterTransaction {RegisterId} recorded after a card payment although {Reason} ({ArticleId})")]
    public static partial void SettledDespite(ILogger logger, Guid registerId, string reason, Guid articleId);

    [LoggerMessage(EventId = 7, Level = LogLevel.Warning, Message = "FiscalGate bypassed {RegisterId} {Code}")]
    public static partial void FiscalBypassed(ILogger logger, Guid registerId, string code);
}
