using Kilian.Api.Articles;
using Kilian.Api.Auth;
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
    internal sealed record ScanOutcome(IResult? Refusal, string Logged, bool Created = false);

    /// <summary>What a manual entry's transaction produced: a refusal, the stale-article case, or the entry it stored (or found again).</summary>
    internal sealed record EntryOutcome(IResult? Refusal, string Logged, bool Created = false, int Revalued = 0, bool ArticleChanged = false);

    /// <summary>The scan's transaction: the run lock, the repeated-id check, the article by EAN and the insert at the default valuation.</summary>
    internal static async Task<ScanOutcome> ScanAsync(KilianDbContext db, Guid id, InventoryScanInput scan, CurrentUser actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        return await db.InTransactionAsync(async transaction =>
        {

            // The run row lock first: the status checked below holds until commit, against a concurrent close, reopen or booking.
            var run = await db.LockAsync<InventoryRun>(id, cancellationToken);
            if (run is null)
            {
                return new ScanOutcome(Preconditions.NotFound(), "notFound");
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
                return new ScanOutcome(Refusal("notOpen"), "notOpen");
            }

            var checkedEan = Ean.Normalise(scan.Ean);
            if (checkedEan.Ean is not { } normalised)
            {
                return new ScanOutcome(Refusal("invalidEan", new Dictionary<string, object?> { ["input"] = scan.Ean }), "invalidEan");
            }

            var article = await db.Articles.AsNoTracking()
                .Include(a => a.Vendor)
                .Where(a => a.Eans.Any(e => e.Ean == normalised))
                .FirstOrDefaultAsync(cancellationToken);
            if (article is null)
            {
                return new ScanOutcome(Refusal("noArticle", new Dictionary<string, object?> { ["ean"] = normalised }), "noArticle");
            }

            // The article row lock (after the run lock, the order of the remember path) until commit: the default valuation read here cannot
            // be replaced by a "Bewertung merken" that commits between the read and the insert and then revalues before this entry exists.
            var lockedArticle = await db.LockAsync<Article>(article.Id, cancellationToken);
            if (lockedArticle is null)
            {
                return new ScanOutcome(Refusal("noArticle", new Dictionary<string, object?> { ["ean"] = normalised }), "noArticle");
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
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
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
            HistoryWriter.Add(db, HistoryEntityType.Article, article.Id, HistoryEvent.Changed, CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()), time.GetUtcNow(), changes);
            await db.SaveChangesAsync(cancellationToken);
        }

        return Valuation.DefaultChanged(before, article)
            ? await Valuation.RevalueOpenRunsAsync(db, article.Id, valuation, cancellationToken, exceptEntryId)
            : 0;
    }

    /// <summary>400 <c>invalidEntryId</c>: the id belongs to an entry of another run.</summary>
    internal static IResult InvalidEntryId() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["entryId"] = ["invalidEntryId"] });

    /// <summary>A 409 or 422 refusal with a <c>code</c> and optional members (the <c>InventoryRefusal</c> schema).</summary>
    internal static IResult Refusal(string code, IReadOnlyDictionary<string, object?>? members = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in members ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        // The state refusal (notOpen) is a 409; the EAN refusals (noArticle, invalidEan) are 422: nothing was saved in either case.
        var status = code is "noArticle" or "invalidEan" ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status409Conflict;
        return Results.Problem(statusCode: status, extensions: extensions);
    }
}
