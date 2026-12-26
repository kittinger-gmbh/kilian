using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Inventory;
using Kilian.Api.MovementReasons;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// The transactions of the movement writes: create, save, discard and revert a draft. Every one runs in one transaction that first
/// locks the movement, then the vendor, then the locations that are chosen or changed (lock order: movement, vendor, articles,
/// locations; see <see cref="MovementFinalizer"/>). Refusals are data (<see cref="DomainRefusal"/>); the endpoint answers them.
/// </summary>
internal static class StockMovementService
{
    /// <summary>The outcome of the create transaction: the new draft's id, or the 409 field conflicts.</summary>
    internal sealed record CreateOutcome(Guid? Id, Dictionary<string, string[]>? Conflicts, DomainRefusal? Refusal = null);

    /// <summary>The outcome of the save transaction: a refusal, or 409 field conflicts, or neither when it was saved.</summary>
    internal sealed record SaveOutcome(DomainRefusal? Refusal, Dictionary<string, string[]>? Conflicts = null);

    /// <summary>The outcome of the discard transaction: a refusal, or the deleted movement and its line count.</summary>
    internal sealed record DiscardOutcome(DomainRefusal? Refusal, StockMovement? Deleted = null, int DeletedLines = 0);

    /// <summary>The outcome of the revert transaction: a refusal, the new draft's id, or <see cref="Raced"/> when the unique index refused it.</summary>
    internal sealed record RevertOutcome(DomainRefusal? Refusal = null, Guid? Id = null, bool Raced = false, int LineCount = 0);

    internal static async Task<CreateOutcome> CreateAsync(
        KilianDbContext db,
        MovementType type,
        MovementDocument document,
        CurrentUser actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var movement = new StockMovement
            {
                Type = type,
                Status = MovementStatus.Draft,
                ReasonId = MovementRules.ServerReason(type),
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };

            var references = await MovementRules.CheckReferences(db, movement, document, cancellationToken);
            if (references.Conflicts.Count > 0)
            {
                return new CreateOutcome(null, references.Conflicts);
            }

            if (await MovementRules.CommissionArticle(db, document, cancellationToken) is { } commission)
            {
                return new CreateOutcome(null, null, commission);
            }

            db.StockMovements.Add(movement);
            var diff = document.Diff(movement);
            await MovementWriter.Apply(db, movement, document, diff, references.Names, cancellationToken);

            var header = MovementHistory.HeaderAfter(movement, document, references.Names);
            var changes = MovementHistory.Created(type, header, document.Lines, references.Names);
            HistoryWriter.Add(db, HistoryEntityType.StockMovement, movement.Id, HistoryEvent.Created, actor, now, changes);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new CreateOutcome(movement.Id, null);
        }, cancellationToken);
    }

    /// <summary>
    /// Saves the whole draft document. <paramref name="rowVersionIsCurrent"/> says whether the request's <c>If-Match</c> matches the
    /// locked movement's version (a mismatch is the 412 refusal).
    /// </summary>
    internal static async Task<SaveOutcome> SaveAsync(
        KilianDbContext db,
        Guid id,
        MovementDocument document,
        Func<byte[], bool> rowVersionIsCurrent,
        CurrentUser actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var movement = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (movement is null)
            {
                return new SaveOutcome(DomainRefusal.NotFound());
            }

            if (!rowVersionIsCurrent(movement.RowVersion))
            {
                return new SaveOutcome(DomainRefusal.PreconditionFailed());
            }

            if (movement.Status != MovementStatus.Draft)
            {
                return new SaveOutcome(DomainRefusal.Conflict("notDraft"));
            }

            await StockMovementQueries.LoadChildren(db, id, cancellationToken);
            if (MovementRules.HeaderLocked(movement, document) is { } locked)
            {
                return new SaveOutcome(locked);
            }

            var references = await MovementRules.CheckReferences(db, movement, document, cancellationToken);
            if (references.Conflicts.Count > 0)
            {
                return new SaveOutcome(null, references.Conflicts);
            }

            if (await MovementRules.CommissionArticle(db, document, cancellationToken) is { } commission)
            {
                return new SaveOutcome(commission);
            }

            if (await MovementRules.VendorMismatch(db, document, cancellationToken) is { } mismatch)
            {
                return new SaveOutcome(mismatch);
            }

            if (await MovementRules.ArticleInactive(db, movement, document, cancellationToken) is { } inactive)
            {
                return new SaveOutcome(inactive);
            }

            var diff = document.Diff(movement);
            var before = MovementHistory.HeaderOf(movement, references.Names);
            var after = MovementHistory.HeaderAfter(movement, document, references.Names);
            var changes = MovementHistory.Changed(movement.Type, before, after, diff, references.Names);

            await MovementWriter.Apply(db, movement, document, diff, references.Names, cancellationToken);

            // Every save bumps the rowversion (so the next one needs the ETag it returned), also when nothing differs.
            db.Entry(movement).Property(m => m.LastChangedAt).IsModified = true;
            if (diff.HasChanges)
            {
                movement.LastChangedAt = now;
                movement.LastChangedById = actor.Id;
                movement.LastChangedByName = actor.DisplayName;
            }

            if (changes.Count > 0)
            {
                await MovementWriter.RecordChange(db, id, actor, now, changes, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SaveOutcome(null);
        }, cancellationToken);
    }

    /// <summary>Deletes the draft with its lines; the history entries stay (they have no foreign key).</summary>
    internal static async Task<DiscardOutcome> DiscardAsync(
        KilianDbContext db,
        Guid id,
        Func<byte[], bool> rowVersionIsCurrent,
        CurrentUser actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // The deleted movement and its line count, for the log line after the transaction (set when the delete is written).
        StockMovement? deleted = null;
        var deletedLines = 0;
        var refusal = await db.InTransactionAsync<DomainRefusal?>(async transaction =>
        {

            var movement = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (movement is null)
            {
                return DomainRefusal.NotFound();
            }

            if (!rowVersionIsCurrent(movement.RowVersion))
            {
                return DomainRefusal.PreconditionFailed();
            }

            if (movement.Status != MovementStatus.Draft)
            {
                return DomainRefusal.Conflict("notDraft");
            }

            await StockMovementQueries.LoadChildren(db, id, cancellationToken);
            var names = await StockMovementQueries.LoadNames(
                db,
                [movement.VendorId],
                StockMovementQueries.MovementLocationIds(movement).Concat(movement.Lines.SelectMany(l => l.Counts.Select(c => (Guid?)c.LocationId))),
                [movement.ReasonId],
                cancellationToken);

            // The history entries have no foreign key, so they stay; the lines and counts go with the movement (cascade).
            HistoryWriter.Add(db, HistoryEntityType.StockMovement, id, HistoryEvent.Deleted, actor, now, MovementHistory.Deleted(movement, names));
            db.StockMovements.Remove(movement);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            deleted = movement;
            deletedLines = movement.Lines.Count;
            return null;
        }, cancellationToken);

        return new DiscardOutcome(refusal, deleted, deletedLines);
    }

    /// <summary>
    /// A finalized movement gets one "Storno" correction draft with the opposite of every ledger row, entered against the current
    /// stock (research R7). The original is locked first, so two reverts of one movement queue up; the unique index on
    /// <c>RevertsMovementId</c> is the backstop (2601 → <c>alreadyReverted</c>).
    /// </summary>
    internal static async Task<RevertOutcome> RevertAsync(
        KilianDbContext db,
        Guid id,
        CurrentUser actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var original = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (original is null)
            {
                return new RevertOutcome(Refusal: DomainRefusal.NotFound());
            }

            // A sale or cancellation is recorded at a register; its correction is the register's, not a revert (feature 010, research R8).
            if (original.Type == MovementType.Sale)
            {
                return new RevertOutcome(Refusal: DomainRefusal.Conflict("notRevertable"));
            }

            if (original.Status != MovementStatus.Finalized)
            {
                return new RevertOutcome(Refusal: DomainRefusal.Conflict("notFinalized"));
            }

            if (await StockMovementQueries.ExistingRevertAsync(db, id, cancellationToken) is { } existing)
            {
                return new RevertOutcome(Refusal: AlreadyReverted(existing));
            }

            var entries = await db.StockEntries.AsNoTracking().Where(e => e.MovementId == id).OrderBy(e => e.Id).ToListAsync(cancellationToken);
            var currentStock = await StockMovementQueries.CurrentStockAsync(db, entries, cancellationToken);
            var lines = MovementLedger.RevertLines(entries, (article, location) => currentStock.GetValueOrDefault((article, location)));

            var names = await StockMovementQueries.LoadNames(db, [], lines.Select(l => (Guid?)l.LocationId), [MovementReason.ReversalId], cancellationToken);
            var articleIds = lines.Select(l => l.ArticleId).Distinct().ToList();
            foreach (var article in await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id)).Select(a => new { a.Id, a.Name }).ToListAsync(cancellationToken))
            {
                names.Articles[article.Id] = article.Name;
            }

            var movement = new StockMovement
            {
                Type = MovementType.Correction,
                Status = MovementStatus.Draft,
                ReasonId = MovementReason.ReversalId,
                RevertsMovementId = id,
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                movement.Lines.Add(new StockMovementLine
                {
                    Id = line.Id,
                    MovementId = movement.Id,
                    Position = (short)i,
                    ArticleId = line.ArticleId,
                    ArticleName = names.Articles.GetValueOrDefault(line.ArticleId, string.Empty),
                    LocationId = line.LocationId,
                    Quantity = line.Quantity,
                    EnteredAs = line.EnteredAs,
                    BaseStock = line.BaseStock,
                });
            }

            db.StockMovements.Add(movement);
            var header = new MovementHeader(
                names.Reason(MovementReason.ReversalId),
                null,
                [],
                null,
                null,
                MovementRef.Of(original.Id, original.Type, original.Status, original.CreatedAt, original.EffectiveAt, (await InventoryRunRef.LoadAsync(db, [original.InventoryRunId], cancellationToken)).GetValueOrDefault(original.InventoryRunId ?? Guid.Empty)));
            HistoryWriter.Add(db, HistoryEntityType.StockMovement, movement.Id, HistoryEvent.Created, actor, now, MovementHistory.Created(MovementType.Correction, header, lines, names));

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another revert of this movement was committed first; the transaction is rolled back and answered by the endpoint.
                await transaction.RollbackAsync(cancellationToken);
                return new RevertOutcome(Raced: true);
            }

            await transaction.CommitAsync(cancellationToken);
            return new RevertOutcome(Id: movement.Id, LineCount: lines.Count);
        }, cancellationToken);
    }

    /// <summary>The 409 <c>alreadyReverted</c> refusal with the existing revert.</summary>
    internal static DomainRefusal AlreadyReverted(MovementRef existing) =>
        DomainRefusal.Conflict("alreadyReverted", new Dictionary<string, object?> { ["movement"] = existing });
}
