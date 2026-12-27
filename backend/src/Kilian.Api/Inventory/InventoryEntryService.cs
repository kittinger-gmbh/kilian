using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>
/// The rules and transactions of the inventory entries (research R5): the scan's transaction, "Bewertung merken" and the refusals. Every
/// transaction takes the run row lock first, then the entry or article rows, as before the split.
/// </summary>
internal static class InventoryEntryService
{
    /// <summary>What a scan's transaction produced: a refusal, or the entry it stored (or found again) and the log outcome.</summary>
    internal sealed record ScanOutcome(DomainRefusal? Refusal, string Logged, bool Created = false);

    /// <summary>What a manual entry's transaction produced: a refusal, the stale-article case, or the entry it stored (or found again).</summary>
    internal sealed record EntryOutcome(DomainRefusal? Refusal, string Logged, bool Created = false, int Revalued = 0, bool ArticleChanged = false, Guid ArticleId = default);

    /// <summary>The scan's transaction: the run lock, the repeated-id check, the article by EAN and the insert at the default valuation.</summary>
    internal static async Task<ScanOutcome> ScanAsync(KilianDbContext db, Guid id, InventoryScanInput scan, CurrentUser actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            // The run row lock first: the status checked below holds until commit, against a concurrent close, reopen or booking.
            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new ScanOutcome(DomainRefusal.NotFound(), "notFound");
            }

            // A repeated id answers with the stored entry, even when the run has been closed since (the retry of a lost response).
            var stored = await db.InventoryEntries.AsNoTracking()
                .Where(e => e.Id == scan.EntryId)
                .Select(e => (Guid?)e.RunId)
                .FirstOrDefaultAsync(cancellationToken);
            if (stored is { } storedRunId)
            {
                return storedRunId == id
                    ? new ScanOutcome(null, "repeated")
                    : new ScanOutcome(InvalidEntryId(), "invalidEntryId");
            }

            if (run.Status != InventoryStatus.Open)
            {
                return new ScanOutcome(DomainRefusal.Conflict("notOpen"), "notOpen");
            }

            var checkedEan = Ean.Normalise(scan.Ean);
            if (checkedEan.Ean is not { } normalised)
            {
                return new ScanOutcome(DomainRefusal.Conflict("invalidEan", new Dictionary<string, object?> { ["input"] = scan.Ean }), "invalidEan");
            }

            var article = await db.Articles.AsNoTracking()
                .Include(a => a.Vendor)
                .Where(a => a.Eans.Any(e => e.Ean == normalised))
                .FirstOrDefaultAsync(cancellationToken);
            if (article is null)
            {
                return new ScanOutcome(DomainRefusal.Conflict("noArticle", new Dictionary<string, object?> { ["ean"] = normalised }), "noArticle");
            }

            // Commission articles are not counted (feature 017, FR-017). Refused before the default valuation, which they may not have.
            if (await CommissionCategory.ArticleIdsAsync(db, [article.Id], cancellationToken) is { Count: > 0 })
            {
                return new ScanOutcome(CommissionRefusal(article.Name), "commissionArticle");
            }

            // The article row lock (after the run lock, the order of the remember path) until commit: the default valuation read here cannot
            // be replaced by a "Bewertung merken" that commits between the read and the insert and then revalues before this entry exists.
            var lockedArticle = await db.LockAsync<Article>(article.Id, cancellationToken);
            if (lockedArticle is null)
            {
                return new ScanOutcome(DomainRefusal.Conflict("noArticle", new Dictionary<string, object?> { ["ean"] = normalised }), "noArticle");
            }

            var (value, _) = Valuation.DefaultFor(lockedArticle);
            var entry = new InventoryEntry
            {
                Id = scan.EntryId,
                RunId = id,
                ArticleId = article.Id,
                Quantity = 1m,
                Valuation = value,
                IsValuationAdjusted = false,
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };
            db.InventoryEntries.Add(entry);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // The id was stored by a parallel request in another run between the check and the insert: the same rules apply.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                var winner = await db.InventoryEntries.AsNoTracking()
                    .Where(e => e.Id == scan.EntryId)
                    .Select(e => e.RunId)
                    .FirstOrDefaultAsync(cancellationToken);
                return winner == id
                    ? new ScanOutcome(null, "repeated")
                    : new ScanOutcome(InvalidEntryId(), "invalidEntryId");
            }

            await transaction.CommitAsync(cancellationToken);
            return new ScanOutcome(null, "saved", Created: true);
        }, cancellationToken);
    }

    /// <summary>
    /// "Bewertung merken": the article takes the entered valuation and its history records the change; when its default valuation changed, the
    /// open runs' entries that are not adjusted take the new default, except <paramref name="exceptEntryId"/>. The caller holds the article's row
    /// lock until commit. Returns the number of entries revalued, or <c>null</c> when <paramref name="articleEtag"/> is stale (nothing written).
    /// </summary>
    internal static async Task<int?> RememberValuationAsync(
        KilianDbContext db,
        CurrentUser actor,
        TimeProvider time,
        Article article,
        decimal valuation,
        string? articleEtag,
        Guid? exceptEntryId,
        CancellationToken cancellationToken)
    {
        if (!ETags.TryParse(articleEtag, out var expected) || !article.RowVersion.AsSpan().SequenceEqual(expected))
        {
            return null;
        }

        await db.Entry(article).Reference(a => a.Category).LoadAsync(cancellationToken);
        await db.Entry(article.Category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
        await db.Entry(article).Collection(a => a.Eans).LoadAsync(cancellationToken);

        var before = ArticleEndpoints.Copy(article);
        article.Valuation = valuation;
        var changes = ArticleHistory.Changed(before, article);
        if (changes.Count > 0)
        {
            HistoryWriter.Add(db, HistoryEntityType.Article, article.Id, HistoryEvent.Changed, actor, time.GetUtcNow(), changes);
            await db.SaveChangesAsync(cancellationToken);
        }

        return Valuation.DefaultChanged(before, article)
            ? await Valuation.RevalueOpenRunsAsync(db, article.Id, valuation, cancellationToken, exceptEntryId)
            : 0;
    }

    /// <summary>409 <c>commissionArticle</c> (feature 017, FR-017): commission goods are not counted; the name tells the user which article.</summary>
    internal static DomainRefusal CommissionRefusal(string articleName) =>
        DomainRefusal.Conflict("commissionArticle", new Dictionary<string, object?> { ["name"] = articleName });

    /// <summary>400 <c>invalidEntryId</c>: the id belongs to an entry of another run.</summary>
    internal static DomainRefusal InvalidEntryId() =>
        DomainRefusal.Validation(new Dictionary<string, string[]> { ["entryId"] = ["invalidEntryId"] });

    /// <summary>The manual save's transaction: the run lock, the article lock, "Bewertung merken" and the insert.</summary>
    internal static async Task<EntryOutcome> CreateAsync(KilianDbContext db, Guid id, InventoryEntryCreateInput input, CurrentUser actor, DateTimeOffset now, TimeProvider time, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            // The run row lock first, as in the scan: the status checked below holds until commit.
            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new EntryOutcome(DomainRefusal.NotFound(), "notFound");
            }

            // A repeated id answers with the stored entry, even when the run has been closed since (the retry of a lost response).
            var stored = await db.InventoryEntries.AsNoTracking()
                .Where(e => e.Id == input.Id)
                .Select(e => (Guid?)e.RunId)
                .FirstOrDefaultAsync(cancellationToken);
            if (stored is { } storedRunId)
            {
                return storedRunId == id
                    ? new EntryOutcome(null, "repeated")
                    : new EntryOutcome(InvalidEntryId(), "invalidEntryId");
            }

            if (run.Status != InventoryStatus.Open)
            {
                return new EntryOutcome(DomainRefusal.Conflict("notOpen"), "notOpen");
            }

            // The article row is locked until commit: with "Bewertung merken" the ETag checked below holds for the write, and without it the
            // default valuation read here cannot be replaced by a concurrent remember between the read and the insert.
            var article = await db.LockAsync<Article>(input.ArticleId, cancellationToken);
            if (article is null)
            {
                return new EntryOutcome(
                    DomainRefusal.Validation(new Dictionary<string, string[]> { ["articleId"] = ["notFound"] }),
                    "articleNotFound");
            }

            // Commission articles are not counted (feature 017, FR-017), also when picked through the advanced search. Refused before the
            // default valuation, which an article without a stored price does not have.
            if (await CommissionCategory.ArticleIdsAsync(db, [article.Id], cancellationToken) is { Count: > 0 })
            {
                return new EntryOutcome(CommissionRefusal(article.Name), "commissionArticle");
            }

            await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
            var defaultValuation = Valuation.DefaultFor(article).Value;
            var revalued = 0;

            if (input.RememberValuation)
            {
                // The other entries are revalued before the saved entry is inserted, so it is never counted in revaluedCount.
                if (await RememberValuationAsync(db, actor, time, article, input.Valuation, input.ArticleEtag, null, cancellationToken) is not { } count)
                {
                    return new EntryOutcome(null, "articleChanged", ArticleChanged: true);
                }

                revalued = count;
            }

            var entry = new InventoryEntry
            {
                Id = input.Id,
                RunId = id,
                ArticleId = article.Id,
                Quantity = input.Quantity,
                Valuation = input.Valuation,
                IsValuationAdjusted = Valuation.IsAdjusted(input.Valuation, defaultValuation, input.RememberValuation),
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };
            db.InventoryEntries.Add(entry);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // The id was stored by a parallel request between the check and the insert; the transaction (and with it any article
                // change of this request) is rolled back here.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                var winner = await db.InventoryEntries.AsNoTracking()
                    .Where(e => e.Id == input.Id)
                    .Select(e => e.RunId)
                    .FirstOrDefaultAsync(cancellationToken);
                return winner == id
                    ? new EntryOutcome(null, "repeated")
                    : new EntryOutcome(InvalidEntryId(), "invalidEntryId");
            }

            await transaction.CommitAsync(cancellationToken);
            return new EntryOutcome(null, "saved", Created: true, Revalued: revalued);
        }, cancellationToken);
    }

    /// <summary>The change transaction: the run lock, the entry lock with its ETag, then the article lock and "Bewertung merken".</summary>
    internal static async Task<EntryOutcome> UpdateAsync(KilianDbContext db, Guid id, Guid entryId, InventoryEntryInput input, Func<byte[], bool> rowVersionIsCurrent, CurrentUser actor, DateTimeOffset now, TimeProvider time, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            // The run row lock first, as in the scan: the status checked below holds until commit. The entry row is locked next, so its
            // ETag is checked again under the lock.
            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new EntryOutcome(DomainRefusal.NotFound(), "notFound");
            }

            var entry = await db.LockAsync<InventoryEntry>(entryId, cancellationToken);
            if (entry is null || entry.RunId != id)
            {
                return new EntryOutcome(DomainRefusal.NotFound(), "notFound");
            }

            if (!rowVersionIsCurrent(entry.RowVersion))
            {
                return new EntryOutcome(DomainRefusal.PreconditionFailed(), "entryChanged");
            }

            if (run.Status != InventoryStatus.Open)
            {
                return new EntryOutcome(DomainRefusal.Conflict("notOpen"), "notOpen");
            }


            // With "Bewertung merken" the article row is locked until commit, so the article ETag checked by the remember step holds for the write.
            var article = input.RememberValuation
                ? await db.LockAsync<Article>(entry.ArticleId, cancellationToken)
                : await db.Articles.FirstOrDefaultAsync(a => a.Id == entry.ArticleId, cancellationToken);
            if (article is null)
            {
                return new EntryOutcome(DomainRefusal.NotFound(), "articleNotFound");
            }

            await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
            var defaultValuation = Valuation.DefaultFor(article).Value;
            var revalued = 0;

            if (input.RememberValuation)
            {
                // The other entries are revalued; this entry is left out here, it takes the entered valuation below.
                if (await RememberValuationAsync(db, actor, time, article, input.Valuation, input.ArticleEtag, entryId, cancellationToken) is not { } count)
                {
                    return new EntryOutcome(null, "articleChanged", ArticleChanged: true, ArticleId: entry.ArticleId);
                }

                revalued = count;
            }

            entry.Quantity = input.Quantity;
            entry.Valuation = input.Valuation;
            entry.IsValuationAdjusted = Valuation.IsAdjusted(input.Valuation, defaultValuation, input.RememberValuation);
            entry.LastChangedAt = now;
            entry.LastChangedById = actor.Id;
            entry.LastChangedByName = actor.DisplayName;

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new EntryOutcome(DomainRefusal.PreconditionFailed(), "entryChanged");
            }

            await transaction.CommitAsync(cancellationToken);
            return new EntryOutcome(null, "saved", Revalued: revalued);
        }, cancellationToken);
    }

    /// <summary>The delete transaction: the run lock, the entry lock with its ETag, then the entry goes from an open run.</summary>
    internal static async Task<EntryOutcome> DeleteAsync(KilianDbContext db, Guid id, Guid entryId, Func<byte[], bool> rowVersionIsCurrent, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new EntryOutcome(DomainRefusal.NotFound(), "notFound");
            }

            var entry = await db.LockAsync<InventoryEntry>(entryId, cancellationToken);
            if (entry is null || entry.RunId != id)
            {
                return new EntryOutcome(DomainRefusal.NotFound(), "notFound");
            }

            if (!rowVersionIsCurrent(entry.RowVersion))
            {
                return new EntryOutcome(DomainRefusal.PreconditionFailed(), "entryChanged");
            }

            if (run.Status != InventoryStatus.Open)
            {
                return new EntryOutcome(DomainRefusal.Conflict("notOpen"), "notOpen");
            }

            db.InventoryEntries.Remove(entry);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new EntryOutcome(DomainRefusal.PreconditionFailed(), "entryChanged");
            }

            await transaction.CommitAsync(cancellationToken);
            return new EntryOutcome(null, "deleted");
        }, cancellationToken);
    }
}
