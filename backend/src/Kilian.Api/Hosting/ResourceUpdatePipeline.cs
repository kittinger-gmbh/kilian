using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Hosting;

/// <summary>What every update, set-active and delete of one resource shares (research R4): where the row comes from and how it answers.</summary>
public sealed record ResourceSpec<TEntity>
    where TEntity : class
{
    public required HistoryEntityType EntityType { get; init; }

    /// <summary>The logger category of the "{Entity} {Id} {Event}" line.</summary>
    public required string LogCategory { get; init; }

    /// <summary>
    /// Reads the tracked row, or <c>null</c> when it does not exist. A feature with a lock chain locks its rows here (<c>db.LockAsync</c>)
    /// and sets <see cref="InTransaction"/>; the callback then runs inside the transaction, so it also re-reads on a retry.
    /// </summary>
    public required Func<KilianDbContext, Guid, CancellationToken, Task<TEntity?>> Load { get; init; }

    /// <summary>Whether the row still exists (untracked); tells a lost race (412) from a concurrent delete (404).</summary>
    public required Func<KilianDbContext, Guid, CancellationToken, Task<bool>> Exists { get; init; }

    public required Func<TEntity, byte[]> RowVersion { get; init; }

    /// <summary>
    /// The 200 body of update and set-active; the pipeline sets the <c>ETag</c> header from the row version before it is called. It runs after
    /// the transaction (if any) is committed, so a slow read never holds the locks. Only a resource that has no update or set-active may leave it out.
    /// </summary>
    public Func<TEntity, CancellationToken, Task<IResult>>? Respond { get; init; }

    /// <summary>
    /// Runs right after a successful <c>SaveChanges</c> and before the commit, in the same try block, so a concurrency exception it
    /// raises is a lost race too (for example the rowversion bump of a category family). Optional.
    /// </summary>
    public Func<KilianDbContext, TEntity, CancellationToken, Task>? AfterSave { get; init; }

    /// <summary>Writes the "{Entity} {Id} {Event}" information line after a successful write.</summary>
    public required Action<ILogger, Guid, HistoryEvent> Log { get; init; }

    /// <summary>Runs the whole operation in <c>InTransactionAsync</c> (for lock chains); a refusal after a failed save rolls it back.</summary>
    public bool InTransaction { get; init; }

    /// <summary>Replaces <c>SaveChangesAsync</c>; for tests that must not reach a database.</summary>
    public Func<KilianDbContext, CancellationToken, Task>? Save { get; init; }
}

/// <summary>The steps that only the update of one resource has.</summary>
public sealed record UpdateSteps<TEntity, TInput>
    where TEntity : class
    where TInput : class
{
    /// <summary>Reads the JSON object into the input, or <c>null</c> when the body is not an object (400).</summary>
    public required Func<HttpRequest, CancellationToken, Task<TInput?>> Read { get; init; }

    /// <summary>Field to error codes; empty when valid (400 otherwise).</summary>
    public required Func<TInput, IReadOnlyDictionary<string, string[]>> Validate { get; init; }

    /// <summary>Writes the input to the tracked row and returns the history changes; empty means nothing changed (no write, same ETag).</summary>
    public required Func<TEntity, TInput, IReadOnlyList<HistoryChange>> Apply { get; init; }

    /// <summary>
    /// Checks that run after validation and before <see cref="Apply"/>, for a feature whose conflicts (and the locks they take) precede the
    /// diff: the refusal comes even when nothing changed. Returns the refusal or <c>null</c>. Optional.
    /// </summary>
    public Func<KilianDbContext, TEntity, TInput, CancellationToken, Task<IResult?>>? Check { get; init; }

    /// <summary>Checks after the no-op detection, for example name uniqueness; returns the refusal or <c>null</c>.</summary>
    public Func<KilianDbContext, TEntity, TInput, CancellationToken, Task<IResult?>>? Conflict { get; init; }

    /// <summary>The refusal for a unique-index violation at save (a racing duplicate); without it the exception is not caught.</summary>
    public Func<IResult>? OnUniqueViolation { get; init; }
}

/// <summary>The steps that only set-active of one resource has.</summary>
public sealed record ActiveSteps<TEntity>
    where TEntity : class
{
    public required Func<TEntity, bool> IsActive { get; init; }

    /// <summary>Sets the flag on the tracked row and returns the history changes for the event (Reactivated or Deactivated).</summary>
    public required Func<TEntity, bool, IReadOnlyList<HistoryChange>> Apply { get; init; }

    /// <summary>Checks after the no-op detection and before <see cref="Apply"/> (further locks, blocking references); returns the refusal or <c>null</c>. Optional.</summary>
    public Func<KilianDbContext, TEntity, bool, CancellationToken, Task<IResult?>>? Refuse { get; init; }
}

/// <summary>The steps that only the delete of one resource has.</summary>
public sealed record DeleteSteps<TEntity>
    where TEntity : class
{
    /// <summary>Refuses the delete while the row is referenced; returns the refusal or <c>null</c>.</summary>
    public required Func<KilianDbContext, ILogger, TEntity, CancellationToken, Task<IResult?>> Refuse { get; init; }

    /// <summary>The old values for the Deleted history entry.</summary>
    public required Func<TEntity, IReadOnlyList<HistoryChange>> Deleted { get; init; }

    /// <summary>After a foreign-key violation at save (a reference appeared after <see cref="Refuse"/>): the refusal, or <c>null</c> to rethrow.</summary>
    public required Func<KilianDbContext, ILogger, CancellationToken, Task<IResult?>> OnForeignKey { get; init; }
}

/// <summary>
/// The ETag-guarded update, set-active and delete of a resource in one place, in the order of research R4: load (404), If-Match
/// presence (428) and value (412), content type (415), body (400), validation (400), no-op detection (200, same ETag), conflicts,
/// history entry and save in one <c>SaveChanges</c>, and a lost race as 412 (row still there) or 404 (row gone).
/// </summary>
public static class ResourceUpdatePipeline
{
    public static Task<IResult> UpdateAsync<TEntity, TInput>(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        Guid id,
        ResourceSpec<TEntity> spec,
        UpdateSteps<TEntity, TInput> steps,
        CancellationToken cancellationToken)
        where TEntity : class
        where TInput : class =>
        Run(db, spec, cancellationToken, async () =>
        {
            var request = context.Request;
            var entity = await spec.Load(db, id, cancellationToken);
            if (Precondition(request, entity, spec) is { } refusal)
            {
                return refusal;
            }

            if (!request.HasJsonContentType())
            {
                return JsonBody.UnsupportedMediaType();
            }

            if (await steps.Read(request, cancellationToken) is not { } input)
            {
                return JsonBody.InvalidBody();
            }

            var errors = steps.Validate(input);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            if (steps.Check is not null && await steps.Check(db, entity!, input, cancellationToken) is { } refused)
            {
                return refused;
            }

            var changes = steps.Apply(entity!, input);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return await Ok(context, db, spec, entity!, cancellationToken);
            }

            if (steps.Conflict is not null && await steps.Conflict(db, entity!, input, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            AddHistory(context, db, time, loggers, id, spec, HistoryEvent.Changed, changes);
            try
            {
                await SaveAsync(db, entity!, spec, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return await LostRace(db, id, spec, cancellationToken);
            }
            catch (DbUpdateException exception) when (steps.OnUniqueViolation is not null && SqlErrors.IsUniqueViolation(exception))
            {
                await Abort(db, cancellationToken);
                return steps.OnUniqueViolation();
            }

            await CommitAsync(db, cancellationToken);
            spec.Log(loggers.CreateLogger(spec.LogCategory), id, HistoryEvent.Changed);
            return await Ok(context, db, spec, entity!, cancellationToken);
        });

    public static Task<IResult> SetActiveAsync<TEntity>(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        Guid id,
        ResourceSpec<TEntity> spec,
        ActiveSteps<TEntity> steps,
        CancellationToken cancellationToken)
        where TEntity : class =>
        Run(db, spec, cancellationToken, async () =>
        {
            var request = context.Request;
            var entity = await spec.Load(db, id, cancellationToken);
            if (Precondition(request, entity, spec) is { } refusal)
            {
                return refusal;
            }

            if (!request.HasJsonContentType())
            {
                return JsonBody.UnsupportedMediaType();
            }

            if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
            }

            if (steps.IsActive(entity!) == isActive)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return await Ok(context, db, spec, entity!, cancellationToken);
            }

            if (steps.Refuse is not null && await steps.Refuse(db, entity!, isActive, cancellationToken) is { } refused)
            {
                return refused;
            }

            var historyEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
            AddHistory(context, db, time, loggers, id, spec, historyEvent, steps.Apply(entity!, isActive));
            try
            {
                await SaveAsync(db, entity!, spec, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return await LostRace(db, id, spec, cancellationToken);
            }

            await CommitAsync(db, cancellationToken);
            spec.Log(loggers.CreateLogger(spec.LogCategory), id, historyEvent);
            return await Ok(context, db, spec, entity!, cancellationToken);
        });

    public static Task<IResult> DeleteAsync<TEntity>(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        Guid id,
        ResourceSpec<TEntity> spec,
        DeleteSteps<TEntity> steps,
        CancellationToken cancellationToken)
        where TEntity : class =>
        Run(db, spec, cancellationToken, async () =>
        {
            var entity = await spec.Load(db, id, cancellationToken);
            if (Precondition(context.Request, entity, spec) is { } refusal)
            {
                return refusal;
            }

            var logger = loggers.CreateLogger(spec.LogCategory);
            if (await steps.Refuse(db, logger, entity!, cancellationToken) is { } inUse)
            {
                return inUse;
            }

            AddHistory(context, db, time, loggers, id, spec, HistoryEvent.Deleted, steps.Deleted(entity!));
            db.Remove(entity!);
            try
            {
                await SaveAsync(db, entity!, spec, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return await LostRace(db, id, spec, cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // A reference appeared between the check and the delete: the foreign key refused it and nothing is written.
                await Abort(db, cancellationToken);
                db.ChangeTracker.Clear();
                if (await steps.OnForeignKey(db, logger, cancellationToken) is not { } refused)
                {
                    throw;
                }

                return refused;
            }

            await CommitAsync(db, cancellationToken);
            spec.Log(logger, id, HistoryEvent.Deleted);
            return Results.NoContent();
        });

    private static Task<IResult> Run<TEntity>(KilianDbContext db, ResourceSpec<TEntity> spec, CancellationToken cancellationToken, Func<Task<IResult>> work)
        where TEntity : class =>
        spec.InTransaction ? db.InTransactionAsync(_ => work(), cancellationToken) : work();

    /// <summary>Existence, If-Match presence, If-Match value (research R4).</summary>
    private static IResult? Precondition<TEntity>(HttpRequest request, TEntity? entity, ResourceSpec<TEntity> spec)
        where TEntity : class =>
        entity is null ? Preconditions.NotFound() : Preconditions.Check(request, spec.RowVersion(entity));

    private static async Task<IResult> Ok<TEntity>(HttpContext context, KilianDbContext db, ResourceSpec<TEntity> spec, TEntity entity, CancellationToken cancellationToken)
        where TEntity : class
    {
        await CommitAsync(db, cancellationToken);
        context.Response.Headers.ETag = ETags.Format(spec.RowVersion(entity));
        return await (spec.Respond ?? throw new InvalidOperationException("This resource has no update or set-active response."))(entity, cancellationToken);
    }

    private static void AddHistory<TEntity>(
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        Guid id,
        ResourceSpec<TEntity> spec,
        HistoryEvent historyEvent,
        IReadOnlyList<HistoryChange> changes)
        where TEntity : class
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        HistoryWriter.Add(db, spec.EntityType, id, historyEvent, actor, time.GetUtcNow(), changes);
    }

    /// <summary>One SaveChanges is one transaction: the row and its history entry, guarded by the rowversion.</summary>
    private static async Task SaveAsync<TEntity>(KilianDbContext db, TEntity entity, ResourceSpec<TEntity> spec, CancellationToken cancellationToken)
        where TEntity : class
    {
        await (spec.Save is null ? db.SaveChangesAsync(cancellationToken) : spec.Save(db, cancellationToken));
        if (spec.AfterSave is not null)
        {
            await spec.AfterSave(db, entity, cancellationToken);
        }
    }

    /// <summary>
    /// Commits the open transaction of a lock-chain operation before the answer is built (the answer may read slowly, for example from a
    /// card terminal, and must not hold the locks); without a transaction nothing is open. The envelope commits nothing more afterwards.
    /// </summary>
    private static async Task CommitAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is { } transaction)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private static async Task<IResult> LostRace<TEntity>(KilianDbContext db, Guid id, ResourceSpec<TEntity> spec, CancellationToken cancellationToken)
        where TEntity : class
    {
        db.ChangeTracker.Clear();
        var exists = await spec.Exists(db, id, cancellationToken);
        await Abort(db, cancellationToken);
        return exists ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
    }

    /// <summary>Rolls back the open transaction of a lock-chain operation after a refused save; without a transaction nothing is open.</summary>
    private static async Task Abort(KilianDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is { } transaction)
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }
}
