using Kilian.Api.Articles;
using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>The valuation rules of the count (research R6): the default valuation, the adjusted flag of an entry, and the revaluation of open runs.</summary>
public static class Valuation
{
    /// <summary>
    /// The default valuation of a counted unit: the article's "Bewertung" when it has one, otherwise its buying price (EK netto). The
    /// basis says which of the two was used.
    /// </summary>
    public static (decimal Value, ValueBasis Basis) DefaultFor(Article article) =>
        article.Valuation is { } valuation
            ? (valuation, ValueBasis.Valuation)
            // Only commission articles may lack a buying price (feature 017), and those are never counted.
            : (article.BuyingPrice ?? throw new InvalidOperationException($"Article {article.Id} has no buying price and cannot be valued."), ValueBasis.BuyingPrice);

    /// <summary>
    /// The adjusted flag of an entry (<c>IsValuationAdjusted</c>): set when the entered valuation differs from the default and the
    /// valuation is not remembered in the article ("Bewertung merken"). An entry edited back to the default is no longer adjusted.
    /// </summary>
    public static bool IsAdjusted(decimal entered, decimal defaultValue, bool rememberValuation) =>
        !rememberValuation && entered != defaultValue;

    /// <summary>
    /// Whether the default valuation of an article changed, so that the open runs take the new default: the stored valuation changed, or
    /// the buying price changed while no valuation is stored.
    /// </summary>
    public static bool DefaultChanged(Article before, Article after) =>
        before.Valuation != after.Valuation
        || (after.Valuation is null && before.BuyingPrice != after.BuyingPrice);

    /// <summary>
    /// Gives every entry of the article that is not adjusted and lies in an open run the new default valuation, in one set-based update.
    /// Returns the number of entries changed. The caller runs it in the transaction of the change of the article or of the entry.
    /// <paramref name="exceptEntryId"/> leaves out the entry that is being saved with its own valuation, so it is not counted.
    /// </summary>
    public static Task<int> RevalueOpenRunsAsync(KilianDbContext db, Guid articleId, decimal newDefault, CancellationToken cancellationToken = default, Guid? exceptEntryId = null)
    {
        var openRuns = db.InventoryRuns.Where(r => r.Status == InventoryStatus.Open).Select(r => r.Id);
        var entries = db.InventoryEntries.Where(e => e.ArticleId == articleId && !e.IsValuationAdjusted && openRuns.Contains(e.RunId));
        if (exceptEntryId is { } except)
        {
            entries = entries.Where(e => e.Id != except);
        }

        return entries.ExecuteUpdateAsync(set => set.SetProperty(e => e.Valuation, newDefault), cancellationToken);
    }

    /// <summary>
    /// What reopening a closed run would change (research R6): its entries that are not individually adjusted and whose valuation differs
    /// from the article's current default, grouped per article and old valuation. Empty for runs that are not closed.
    /// </summary>
    public static async Task<RevaluationPreviewResponse> PreviewAsync(KilianDbContext db, InventoryRun run, CancellationToken cancellationToken = default)
    {
        if (run.Status != InventoryStatus.Closed)
        {
            return new RevaluationPreviewResponse([]);
        }

        var groups = await (
                from e in db.InventoryEntries.AsNoTracking()
                join a in db.Articles.AsNoTracking() on e.ArticleId equals a.Id
                // An article without a default value (commission, feature 017) is never counted; the filter keeps the value below non-null.
                where e.RunId == run.Id && !e.IsValuationAdjusted && (a.Valuation ?? a.BuyingPrice) != null && e.Valuation != (a.Valuation ?? a.BuyingPrice)
                group e by new { a.Id, a.Name, Old = e.Valuation, New = (a.Valuation ?? a.BuyingPrice)!.Value } into g
                select new { g.Key.Id, g.Key.Name, g.Key.Old, g.Key.New, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return new RevaluationPreviewResponse(groups
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id).ThenBy(g => g.Old)
            .Select(g => new RevaluationItemResponse(new RevaluationArticle(g.Id, g.Name), g.Old, g.New, g.Count))
            .ToList());
    }

    /// <summary>
    /// Sets every entry of the run that is not individually adjusted to its article's current default, in one set-based update (the same
    /// entries as <see cref="PreviewAsync"/>). Returns the number of entries changed. The caller runs it in the reopen transaction.
    /// </summary>
    public static Task<int> RevalueRunAsync(KilianDbContext db, Guid runId, CancellationToken cancellationToken = default) =>
        db.InventoryEntries
            .Where(e => e.RunId == runId
                && !e.IsValuationAdjusted
                // As in the preview: only articles that have a default value.
                && db.Articles.Any(a => a.Id == e.ArticleId && (a.Valuation ?? a.BuyingPrice) != null)
                && e.Valuation != db.Articles.Where(a => a.Id == e.ArticleId).Select(a => (a.Valuation ?? a.BuyingPrice)!.Value).First())
            .ExecuteUpdateAsync(
                set => set.SetProperty(e => e.Valuation, e => db.Articles.Where(a => a.Id == e.ArticleId).Select(a => (a.Valuation ?? a.BuyingPrice)!.Value).First()),
                cancellationToken);
}

/// <summary>The <c>article</c> of an item of the revaluation preview.</summary>
public sealed record RevaluationArticle(Guid Id, string Name);

/// <summary>One item of the <c>RevaluationPreview</c>: the valuation of an article's entries before and after.</summary>
public sealed record RevaluationItemResponse(RevaluationArticle Article, decimal OldValuation, decimal NewValuation, int EntryCount);

/// <summary>The <c>RevaluationPreview</c> schema (registered under that name in <c>OpenApiExtensions</c>).</summary>
public sealed record RevaluationPreviewResponse(IReadOnlyList<RevaluationItemResponse> Items);
