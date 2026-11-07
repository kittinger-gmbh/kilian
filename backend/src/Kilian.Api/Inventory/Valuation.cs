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
            : (article.BuyingPrice, ValueBasis.BuyingPrice);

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
}
