using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Data;

/// <summary>
/// Pessimistic row locks for the rules that span several rows (research R5), for example "a category needs an active
/// account" against a concurrent deactivation of that account.
/// <para>
/// <b>Lock order</b> (always acquire in this order, to rule out deadlocks): tax rate, then proceeds account, then
/// parent category, then subcategory.
/// </para>
/// <para>
/// <b>Lock order of the point of sale</b> (feature 010, research R6): register, then register state, then the customer of the sale
/// (feature 015, R6), then articles (by id, see <see cref="LockIdsAsync{TEntity}"/>), then locations. Taxes and accounts are not locked by sales.
/// </para>
/// Because the context uses a retrying execution strategy, a user transaction must run inside
/// <see cref="TransactionExtensions.InTransactionAsync{T}"/>.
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

    /// <summary>
    /// Locks the rows with the given ids <c>WITH (UPDLOCK, ROWLOCK)</c> in one statement, in the index order of the id column (<c>ORDER BY</c>), and returns the ids that exist.
    /// Every caller that locks several rows takes them this way, so two transactions cannot wait for each other (research R6).
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active on <paramref name="db"/>.</exception>
    public static async Task<List<Guid>> LockIdsAsync<TEntity>(this DbContext db, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        where TEntity : class
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A row lock needs an active transaction; begin one before locking.");
        }

        if (ids.Count == 0)
        {
            return [];
        }

        var entityType = db.Model.FindEntityType(typeof(TEntity))
            ?? throw new InvalidOperationException($"{typeof(TEntity).Name} is not part of the model.");
        var table = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var key = entityType.FindPrimaryKey()!.Properties.Single().GetColumnName();
        var qualified = schema is null ? $"[{table}]" : $"[{schema}].[{table}]";
        var placeholders = string.Join(", ", Enumerable.Range(0, ids.Count).Select(i => "{" + i + "}"));

#pragma warning disable EF1002 // Identifiers come from the model, never from input; the ids are parameters.
        return await db.Database
            .SqlQueryRaw<Guid>($"SELECT [{key}] AS [Value] FROM {qualified} WITH (UPDLOCK, ROWLOCK) WHERE [{key}] IN ({placeholders}) ORDER BY [{key}]", ids.Cast<object>().ToArray())
            .ToListAsync(cancellationToken);
#pragma warning restore EF1002
    }

    /// <summary>
    /// Locks the register row <c>WITH (UPDLOCK, ROWLOCK)</c> (first in the point-of-sale lock order) and returns it, or <c>null</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active on <paramref name="db"/>.</exception>
    public static Task<Register?> LockRegisterAsync(this KilianDbContext db, Guid registerId, CancellationToken cancellationToken) =>
        db.LockAsync<Register>(registerId, cancellationToken);

    /// <summary>
    /// Locks the cash state of a register <c>WITH (UPDLOCK, ROWLOCK)</c> (after the register row, before the articles) and returns it, or
    /// <c>null</c>. The state is keyed by <c>RegisterId</c>; every sale, deposit, withdrawal, closing and reopening serialises on this row.
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active on <paramref name="db"/>.</exception>
    public static Task<RegisterState?> LockStateAsync(this KilianDbContext db, Guid registerId, CancellationToken cancellationToken) =>
        db.LockAsync<RegisterState>(registerId, cancellationToken);

    /// <summary>
    /// Takes the application lock <c>printers</c> (<c>sp_getapplock</c>, exclusive, transaction owner) that serialises every printer write, including
    /// the Microsoft Graph call inside the transaction (feature 011, research R3). Released when the transaction ends; waits for
    /// <paramref name="timeout"/> (default 30 s).
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active, or the lock was not granted in time.</exception>
    public static Task LockPrintersAsync(this KilianDbContext db, CancellationToken cancellationToken, TimeSpan? timeout = null) =>
        db.GetPrintersLockAsync("Exclusive", cancellationToken, timeout);

    /// <summary>
    /// Takes the application lock <c>printers</c> in <c>Shared</c> mode: a register that chooses a receipt printer holds it while it checks the
    /// printer, so a printer delete (exclusive) cannot slip in between the check and the commit (feature 012, research R12). Shared holders do
    /// not block each other.
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is active, or the lock was not granted in time.</exception>
    public static Task LockPrintersSharedAsync(this KilianDbContext db, CancellationToken cancellationToken, TimeSpan? timeout = null) =>
        db.GetPrintersLockAsync("Shared", cancellationToken, timeout);

    private static async Task GetPrintersLockAsync(this KilianDbContext db, string mode, CancellationToken cancellationToken, TimeSpan? timeout)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The printers lock needs an active transaction; begin one before locking.");
        }

        var milliseconds = (int)(timeout ?? TimeSpan.FromSeconds(30)).TotalMilliseconds;
        var result = new Microsoft.Data.SqlClient.SqlParameter("@result", System.Data.SqlDbType.Int) { Direction = System.Data.ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = 'printers', @LockMode = @mode, @LockOwner = 'Transaction', @LockTimeout = @timeout",
            [result, new Microsoft.Data.SqlClient.SqlParameter("@mode", mode), new Microsoft.Data.SqlClient.SqlParameter("@timeout", milliseconds)],
            cancellationToken);

        if (result.Value is not int code || code < 0)
        {
            throw new InvalidOperationException("The printers lock could not be taken (sp_getapplock returned " + result.Value + ").");
        }
    }
}
