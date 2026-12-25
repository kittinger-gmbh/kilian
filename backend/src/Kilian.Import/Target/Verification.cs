using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Report;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Import.Target;

/// <summary>
/// The checks of what was written, run inside the transaction after the write (research R11). Part 1 compares the number of records per
/// kind with the plan. Part 2 compares the stock per article and location with the old rows.
/// </summary>
public static class TargetVerification
{
    /// <summary>
    /// Compares the number of records per kind in the target with the plan.
    /// </summary>
    /// <param name="plan">The plan that was written.</param>
    /// <param name="context">The context of the open transaction.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>One German line per kind whose count differs, empty when all match.</returns>
    public static async Task<IReadOnlyList<string>> CountDeviationsAsync(
        MasterDataPlan plan,
        KilianDbContext context,
        CancellationToken cancellationToken)
    {
        var deviations = new List<string>();
        Compare(deviations, "Steuersätze", plan.TaxRates.Count, await context.TaxRates.CountAsync(cancellationToken));
        Compare(deviations, "Erlöskonten", plan.Accounts.Count, await context.ProceedsAccounts.CountAsync(cancellationToken));
        Compare(deviations, "Lieferanten", plan.Vendors.Count, await context.Vendors.CountAsync(cancellationToken));
        Compare(deviations, "Kategorien", plan.Categories.Count, await context.Categories.CountAsync(c => c.Id != Category.CommissionId, cancellationToken));
        Compare(deviations, "Artikel", plan.Articles.Count, await context.Articles.CountAsync(cancellationToken));
        Compare(deviations, "Lagerorte", plan.Locations.Count, await context.StockLocations.CountAsync(cancellationToken));
        return deviations;
    }

    /// <summary>
    /// Compares the stock per (article, location) in the target with the stock the old rows give (research R11, part 2). The expected stock
    /// is computed straight from the old rows: every row that is carried over books its <see cref="MovementClassifier.Effects"/> on the
    /// surviving article (<see cref="MasterDataPlan.ArticleIdByOldId"/>) and the new location (<see cref="MasterDataPlan.LocationIdByOldId"/>);
    /// bookkeeping places book nothing. The target side is one grouped <c>SUM(Delta)</c> over <c>StockEntries</c>. Movement grouping and
    /// the writer are not involved.
    /// </summary>
    /// <param name="plan">The plan that was written (article and location ids).</param>
    /// <param name="rows">All classified old movement rows.</param>
    /// <param name="context">The context of the open transaction.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One German line per (article, location) whose stock differs; empty when all match.</returns>
    public static async Task<IReadOnlyList<string>> StockDeviationsAsync(
        MasterDataPlan plan,
        IReadOnlyList<MovementRowClass> rows,
        KilianDbContext context,
        CancellationToken cancellationToken)
    {
        var expected = new Dictionary<(Guid Article, Guid Location), decimal>();
        foreach (var row in rows.Where(row => row.Kind != MovementRowKind.Skipped))
        {
            var article = plan.ArticleIdByOldId[row.Row.ArticleOldId];
            foreach (var (place, delta) in MovementClassifier.Effects(row).Where(effect => !BookkeepingPlaces.Contains(effect.Place)))
            {
                var key = (article, plan.LocationIdByOldId[place]);
                expected[key] = expected.GetValueOrDefault(key) + delta;
            }
        }

        var actual = await context.StockEntries
            .GroupBy(entry => new { entry.ArticleId, entry.LocationId })
            .Select(group => new { group.Key.ArticleId, group.Key.LocationId, Sum = group.Sum(entry => entry.Delta) })
            .ToListAsync(cancellationToken);
        var actualByKey = actual.ToDictionary(item => (item.ArticleId, item.LocationId), item => item.Sum);

        var articleNames = plan.Articles.ToDictionary(article => article.Id, article => article.Name);
        var locationNames = plan.Locations.ToDictionary(location => location.Id, location => location.Name);
        var deviations = new List<string>();
        foreach (var key in expected.Keys.Union(actualByKey.Keys).OrderBy(key => articleNames.GetValueOrDefault(key.Item1), StringComparer.Ordinal)
                     .ThenBy(key => locationNames.GetValueOrDefault(key.Item2), StringComparer.Ordinal))
        {
            var want = expected.GetValueOrDefault(key);
            var have = actualByKey.GetValueOrDefault(key);
            if (want != have)
            {
                deviations.Add(
                    $"{articleNames.GetValueOrDefault(key.Item1, key.Item1.ToString())} / {locationNames.GetValueOrDefault(key.Item2, key.Item2.ToString())}: "
                    + $"erwartet {Quantity(want)}, im Ziel {Quantity(have)}");
            }
        }

        return deviations;
    }

    private static void Compare(List<string> deviations, string kind, int expected, int actual)
    {
        if (expected != actual)
        {
            deviations.Add($"{kind}: erwartet {expected}, im Ziel {actual}");
        }
    }

    private static string Quantity(decimal value) => value.ToString("0.###", ReportFormat.Culture);
}
