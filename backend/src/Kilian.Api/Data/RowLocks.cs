using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Data;

/// <summary>
/// Pessimistic row locks for the rules that span several rows (research R5), for example "a category needs an active
/// account" against a concurrent deactivation of that account.
/// <para>
/// <b>Lock order</b> (always acquire in this order, to rule out deadlocks): tax rate, then proceeds account, then
/// parent category, then subcategory.
/// </para>
/// Because the context uses a retrying execution strategy, a user transaction must run inside
/// <c>db.Database.CreateExecutionStrategy().ExecuteAsync(...)</c>.
/// </summary>
public static class RowLocks
{
    /// <summary>
    /// Reads the row with the given id from <paramref name="set"/> <c>WITH (UPDLOCK, ROWLOCK)</c>; the lock is held until the
    /// current transaction ends. Returns <c>null</c> when the row does not exist.
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active on <paramref name="db"/>.</exception>
    public static async Task<TEntity?> LockAsync<TEntity>(this DbContext db, Guid id, CancellationToken cancellationToken)
        where TEntity : class
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A row lock needs an active transaction; begin one before locking.");
        }

        var entityType = db.Model.FindEntityType(typeof(TEntity))
            ?? throw new InvalidOperationException($"{typeof(TEntity).Name} is not part of the model.");
        var table = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var key = entityType.FindPrimaryKey()!.Properties.Single().GetColumnName();
        var qualified = schema is null ? $"[{table}]" : $"[{schema}].[{table}]";

#pragma warning disable EF1002 // Identifiers come from the model, never from input; the id is a parameter.
        return await db.Set<TEntity>()
            .FromSqlRaw($"SELECT * FROM {qualified} WITH (UPDLOCK, ROWLOCK) WHERE [{key}] = {{0}}", id)
            .AsTracking()
            .FirstOrDefaultAsync(cancellationToken);
#pragma warning restore EF1002
    }
}
