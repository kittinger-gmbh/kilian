using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.CardTerminals;

/// <summary>
/// The menu lock step of the card terminal writes: one lock request at the device (SumUp, outside any transaction), the table of
/// research R17 and the save of the terminal with its history entry.
/// </summary>
internal static class CardTerminalService
{
    /// <summary>
    /// Runs one lock request with the PIN sequence (research R3) for <paramref name="terminal"/>, applies the table of research R17
    /// (<see cref="MenuLockService.Apply"/>) and saves the terminal with its history entry: <c>menuLockActivated</c> on success,
    /// <c>menuLockFailed</c> only when the answer proved nothing, none for "not supported". <paramref name="pin"/> is the PIN to set when
    /// given, otherwise a new one is generated. Never a PIN in an entry or a log line.
    /// </summary>
    internal static async Task RunLockAsync(
        KilianDbContext db,
        MenuLockService locks,
        CardTerminalStatusService statuses,
        TimeProvider time,
        CurrentUser actor,
        CardTerminal terminal,
        ILogger logger,
        CancellationToken cancellationToken,
        string? pin = null)
    {
        var attempt = await locks.SetLockAsync(terminal, pin ?? MenuLockService.NewPin(null), cancellationToken);
        var previousError = terminal.MenuLockError;
        MenuLockService.Apply(terminal, attempt);
        switch (attempt.Outcome)
        {
            case MenuLockOutcome.Supported:
                HistoryWriter.Add(db, HistoryEntityType.CardTerminal, terminal.Id, HistoryEvent.MenuLockActivated, actor, time.GetUtcNow(), CardTerminalHistory.LockError(previousError, null));
                break;
            case MenuLockOutcome.Unproven:
                HistoryWriter.Add(db, HistoryEntityType.CardTerminal, terminal.Id, HistoryEvent.MenuLockFailed, actor, time.GetUtcNow(), CardTerminalHistory.LockError(previousError, attempt.Error));
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        statuses.Forget(terminal.Id);
        logger.LogInformation(
            "CardTerminalLock {TerminalId} {Outcome} {Code}",
            terminal.Id,
            attempt.Outcome switch
            {
                MenuLockOutcome.Supported => "activated",
                MenuLockOutcome.Unsupported => "unsupported",
                _ => "failed",
            },
            attempt.Error ?? "none");
    }
}
