using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>
/// Notes the outcome of a call to the fiskaltrust cloud cashbox (feature 012, T129; research R26; spec FR-048): the in-memory <see cref="FiscalSigningHealth"/> (the 3 s rule) and
/// the single row of <c>FiscalConnectionStates</c> (the status of the connection). Called by the echo of the status, the queue check and every signing attempt of
/// <see cref="FiscalSigningWorker"/>. One conditional-free update of the single row (last writer wins, no history). A failed write is logged by its exception type
/// only and never stops the caller: the status is a report, not a precondition of signing.
/// </summary>
public sealed class FiscalConnectionRecorder(IServiceScopeFactory scopes, FiscalSigningHealth health, TimeProvider time, ILogger<FiscalConnectionRecorder> logger)
{
    /// <summary>Stores <paramref name="outcome"/> with the HTTP status (when the cloud answered) and the duration of the call (diagnostics). Returns the time it was stored.</summary>
    public async Task<DateTimeOffset> RecordAsync(FiscalConnectionOutcome outcome, int? httpStatus, TimeSpan? duration, CancellationToken cancellationToken)
    {
        var at = time.GetUtcNow();
        health.Record(ToCallOutcome(outcome), at, httpStatus);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            var status = httpStatus is > 0 and <= short.MaxValue ? (short?)httpStatus.Value : null;
            var milliseconds = duration is { } span ? (int?)Math.Min((long)span.TotalMilliseconds, int.MaxValue) : null;
            await db.FiscalConnectionStates.Where(s => s.Id == FiscalConnectionState.SingleId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.LastEchoAt, (DateTimeOffset?)at)
                        .SetProperty(x => x.Outcome, (FiscalConnectionOutcome?)outcome)
                        .SetProperty(x => x.HttpStatus, status)
                        .SetProperty(x => x.DurationMs, milliseconds),
                    cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("FiscalConnectionState not written: {ExceptionType}", exception.GetType().Name);
        }

        return at;
    }

    private static FiscalCallOutcome ToCallOutcome(FiscalConnectionOutcome outcome) => outcome switch
    {
        FiscalConnectionOutcome.Ok => FiscalCallOutcome.Ok,
        FiscalConnectionOutcome.Unreachable => FiscalCallOutcome.Unreachable,
        _ => FiscalCallOutcome.CredentialsRejected,
    };
}
