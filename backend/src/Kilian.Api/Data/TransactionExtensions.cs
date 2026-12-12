using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kilian.Api.Data;

/// <summary>
/// The retry-and-transaction envelope of every write that spans several statements. The context uses a retrying execution
/// strategy, so a user transaction must run inside <c>CreateExecutionStrategy().ExecuteAsync(...)</c>; this extension is the only place that does.
/// </summary>
public static class TransactionExtensions
{
    /// <summary>
    /// Runs <paramref name="work"/> in a transaction inside the execution strategy of <paramref name="db"/> and returns its result.
    /// <para>
    /// Every attempt (the first and each retry) starts by clearing the change tracker (unless <paramref name="clearChangeTracker"/> is
    /// <c>false</c>) and opens a new transaction, so <paramref name="work"/> must read its state again and take its locks (see <see cref="RowLocks"/>, in the
    /// documented lock order) inside the callback. Fields the callback sets for the caller must be reset at the start of the callback.
    /// </para>
    /// <para>
    /// When <paramref name="work"/> returns and the transaction is still open, it is committed. A callback that writes and then refuses, or
    /// that must keep working after a failed save, ends the transaction itself with <see cref="IDbContextTransaction.RollbackAsync"/> (or
    /// <see cref="IDbContextTransaction.CommitAsync"/> when it needs the commit earlier); the envelope then does nothing more. An
    /// exception leaves the transaction uncommitted, which rolls it back, and is rethrown unless the strategy retries it.
    /// </para>
    /// </summary>
    /// <param name="db">The context; it must not have a transaction open.</param>
    /// <param name="work">The callback, called with the transaction of the current attempt.</param>
    /// <param name="cancellationToken">Cancels opening and committing the transaction; the callback passes it on to its own calls.</param>
    /// <param name="clearChangeTracker"><c>false</c> keeps the entities tracked before the envelope (only for callers that rely on them).</param>
    public static async Task<T> InTransactionAsync<T>(
        this DbContext db,
        Func<IDbContextTransaction, Task<T>> work,
        CancellationToken cancellationToken,
        bool clearChangeTracker = true)
    {
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            if (clearChangeTracker)
            {
                db.ChangeTracker.Clear();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var result = await work(transaction);
            if (ReferenceEquals(db.Database.CurrentTransaction, transaction))
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        });
    }
}
