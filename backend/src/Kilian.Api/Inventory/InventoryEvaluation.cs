using System.Globalization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Inventory;

/// <summary>Which rows of the evaluation are shown (query <c>view</c>): all, those with a difference, or those not counted at all.</summary>
public enum EvaluationView
{
    All,
    Differences,
    Missing,
}

/// <summary>The column the evaluation is ordered by (query parameter <c>sort</c>, feature 008).</summary>
public enum EvaluationSortKey
{
    Article,
    Vendor,
    Factor,
    Value,
    Stock,
    Counted,
    Difference,
}

/// <summary>The article and vendor data of one evaluation row.</summary>
public sealed record EvaluationArticle(
    Guid Id,
    string Name,
    string? ManufacturerNumber,
    bool IsActive,
    Guid VendorId,
    string VendorName,
    decimal CalculationFactor,
    decimal? Valuation,
    decimal BuyingPrice,
    IReadOnlyList<string> Eans);

/// <summary>The stock of an article at the evaluation's moment: the sum of its ledger deltas; may be 0.</summary>
public sealed record StockSum(Guid ArticleId, decimal Stock);

/// <summary>
/// What was counted of an article at one valuation: Σ quantity and Σ quantity × valuation of its entries with that (valuation, isAdjusted).
/// An article has one group per distinct pair.
/// </summary>
public sealed record CountedSum(Guid ArticleId, decimal UnitValue, bool IsAdjusted, decimal Counted, decimal CountedValue);

/// <summary>One valuation group of an evaluation row: the counted quantity and value at one valuation.</summary>
public sealed record ValuationGroup(decimal UnitValue, bool IsAdjusted, decimal Counted, decimal CountedValue);

/// <summary>The view and the column filters of the evaluation; <c>null</c> means no filter. Ranges are inclusive.</summary>
public sealed record EvaluationCriteria(
    EvaluationView View = EvaluationView.All,
    string? Article = null,
    Guid? VendorId = null,
    decimal? CalculationFactor = null,
    ValueBasis? ValueBasis = null,
    decimal? StockFrom = null,
    decimal? StockTo = null,
    decimal? CountedFrom = null,
    decimal? CountedTo = null,
    decimal? DifferenceFrom = null,
    decimal? DifferenceTo = null,
    EvaluationSortKey? Sort = null,
    SortDirection Direction = SortDirection.Asc);

/// <summary>One evaluated article.</summary>
public sealed record EvaluationRow(
    Guid ArticleId,
    string ArticleName,
    string? ManufacturerNumber,
    bool IsActive,
    Guid VendorId,
    string VendorName,
    decimal CalculationFactor,
    decimal UnitValue,
    ValueBasis ValueBasis,
    decimal Stock,
    decimal Counted,
    decimal Difference,
    decimal CountedValue,
    IReadOnlyList<string> Eans,
    IReadOnlyList<ValuationGroup> Valuations);

/// <summary>The value summary over a set of rows, in euros rounded to cents.</summary>
public sealed record EvaluationSummary(int ArticleCount, decimal CountedValue, decimal StockValue, decimal DifferenceValue);

/// <summary>The filter options: the vendors and calculation factors that occur in the rows of the evaluation.</summary>
public sealed record EvaluationOptions(IReadOnlyList<(Guid Id, string Name)> Vendors, IReadOnlyList<decimal> CalculationFactors);

/// <summary>One page of the evaluation with the counts, the summaries of the shown and of all rows, and the options.</summary>
public sealed record EvaluationResult(
    IReadOnlyList<EvaluationRow> Rows,
    int Page,
    int PageCount,
    int MatchCount,
    int TotalCount,
    EvaluationSummary Shown,
    EvaluationSummary All,
    EvaluationOptions Options);

/// <summary>
/// The evaluation of a count (research R7, data-model "Derived values") as pure functions: the rows are the union of the articles with
/// a stock sum other than 0 and the counted articles; view, filters, sort and paging run in memory.
/// </summary>
public static class InventoryEvaluation
{
    /// <summary>Rows per page.</summary>
    public const int PageSize = 50;

    /// <summary>The longest article filter.</summary>
    public const int ArticleFilterMaxLength = 200;

    /// <summary>The query refusals as (field, code); empty when the query is valid.</summary>
    public static IReadOnlyList<(string Field, string Code)> Validate(EvaluationCriteria criteria, int page)
    {
        var errors = new List<(string, string)>();
        if (criteria.StockFrom > criteria.StockTo)
        {
            errors.Add(("stockFrom", "invalidRange"));
        }

        if (criteria.CountedFrom > criteria.CountedTo)
        {
            errors.Add(("countedFrom", "invalidRange"));
        }

        if (criteria.DifferenceFrom > criteria.DifferenceTo)
        {
            errors.Add(("differenceFrom", "invalidRange"));
        }

        if (criteria.Article is { Length: > ArticleFilterMaxLength })
        {
            errors.Add(("article", "tooLong"));
        }

        if (page < 1)
        {
            errors.Add(("page", "outOfRange"));
        }

        return errors;
    }

    /// <summary>The rows of <paramref name="page"/> (beyond the last page: the last page) with all counts. Entries of articles that are not in <paramref name="articles"/> are ignored.</summary>
    public static EvaluationResult Compute(
        IReadOnlyList<EvaluationArticle> articles,
        IReadOnlyList<StockSum> stock,
        IReadOnlyList<CountedSum> counted,
        EvaluationCriteria criteria,
        int page)
    {
        var all = Rows(articles, stock, counted);

        var matches = Ordered(all.Where(row => Matches(row, criteria)), criteria).ToList();

        var pageCount = Math.Max(1, (matches.Count + PageSize - 1) / PageSize);
        var shownPage = Math.Min(Math.Max(page, 1), pageCount);
        var rows = matches.Skip((shownPage - 1) * PageSize).Take(PageSize).ToList();

        var options = new EvaluationOptions(
            all.Select(r => (r.VendorId, r.VendorName)).Distinct().OrderBy(v => v.VendorName, StringComparer.OrdinalIgnoreCase).ThenBy(v => v.VendorId).ToList(),
            all.Select(r => r.CalculationFactor).Distinct().Order().ToList());

        return new EvaluationResult(rows, shownPage, pageCount, matches.Count, all.Count, Summarize(matches), Summarize(all), options);
    }

    /// <summary>Text compares by German rules ignoring capitalisation (Ä next to A); the default order stays ordinal as before.</summary>
    private static readonly StringComparer German = StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), ignoreCase: true);

    /// <summary>
    /// The order of the rows (feature 008, research R4): the chosen column in the chosen direction, then the default order (vendor name, article
    /// name, article id) in both directions so that equal values page stably. Without a sort it is the default order alone.
    /// </summary>
    private static IOrderedEnumerable<EvaluationRow> Ordered(IEnumerable<EvaluationRow> rows, EvaluationCriteria criteria)
    {
        var descending = criteria.Direction == SortDirection.Desc;
        IOrderedEnumerable<EvaluationRow> By<TKey>(Func<EvaluationRow, TKey> key, IComparer<TKey>? comparer = null) =>
            descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

        var chosen = criteria.Sort switch
        {
            EvaluationSortKey.Article => By(r => r.ArticleName, German),
            EvaluationSortKey.Vendor => By(r => r.VendorName, German),
            EvaluationSortKey.Factor => By(r => r.CalculationFactor),
            EvaluationSortKey.Value => By(r => r.UnitValue),
            EvaluationSortKey.Stock => By(r => r.Stock),
            EvaluationSortKey.Counted => By(r => r.Counted),
            EvaluationSortKey.Difference => By(r => r.Difference),
            _ => null,
        };

        return (chosen is null
                ? rows.OrderBy(r => r.VendorName, StringComparer.OrdinalIgnoreCase)
                : chosen.ThenBy(r => r.VendorName, StringComparer.OrdinalIgnoreCase))
            .ThenBy(r => r.ArticleName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ArticleId);
    }

    /// <summary>
    /// All evaluated rows, unfiltered and unsorted: the articles with a stock sum other than 0 or a counted quantity. Entries of articles
    /// that are not in <paramref name="articles"/> are ignored.
    /// </summary>
    public static IReadOnlyList<EvaluationRow> Rows(
        IReadOnlyList<EvaluationArticle> articles,
        IReadOnlyList<StockSum> stock,
        IReadOnlyList<CountedSum> counted)
    {
        var stockById = new Dictionary<Guid, decimal>();
        foreach (var entry in stock)
        {
            if (entry.Stock != 0)
            {
                stockById[entry.ArticleId] = stockById.GetValueOrDefault(entry.ArticleId) + entry.Stock;
            }
        }

        var groupsById = new Dictionary<Guid, List<ValuationGroup>>();
        foreach (var entry in counted)
        {
            if (!groupsById.TryGetValue(entry.ArticleId, out var groups))
            {
                groupsById[entry.ArticleId] = groups = [];
            }

            var existing = groups.FindIndex(g => g.UnitValue == entry.UnitValue && g.IsAdjusted == entry.IsAdjusted);
            if (existing < 0)
            {
                groups.Add(new ValuationGroup(entry.UnitValue, entry.IsAdjusted, entry.Counted, entry.CountedValue));
            }
            else
            {
                var merged = groups[existing];
                groups[existing] = merged with { Counted = merged.Counted + entry.Counted, CountedValue = merged.CountedValue + entry.CountedValue };
            }
        }

        var all = new List<EvaluationRow>();
        foreach (var article in articles)
        {
            var hasCounted = groupsById.TryGetValue(article.Id, out var groups);
            if (!hasCounted && !stockById.ContainsKey(article.Id))
            {
                continue;
            }

            var ordered = SortGroups(groups ?? []);
            var countedQuantity = ordered.Sum(g => g.Counted);
            var stockQuantity = stockById.GetValueOrDefault(article.Id);
            var (unitValue, basis) = article.Valuation is { } valuation
                ? (valuation, ValueBasis.Valuation)
                : (article.BuyingPrice, ValueBasis.BuyingPrice);
            all.Add(new EvaluationRow(
                article.Id,
                article.Name,
                article.ManufacturerNumber,
                article.IsActive,
                article.VendorId,
                article.VendorName,
                article.CalculationFactor,
                unitValue,
                basis,
                stockQuantity,
                countedQuantity,
                countedQuantity - stockQuantity,
                ordered.Sum(g => g.CountedValue),
                article.Eans,
                ordered));
        }

        return all;
    }

    /// <summary>The valuation groups in their fixed order: not adjusted first, then adjusted; within each by unit value descending.</summary>
    private static List<ValuationGroup> SortGroups(List<ValuationGroup> groups) =>
        groups.OrderBy(g => g.IsAdjusted).ThenByDescending(g => g.UnitValue).ToList();

    private static bool Matches(EvaluationRow row, EvaluationCriteria c)
    {
        var viewMatches = c.View switch
        {
            EvaluationView.Differences => row.Difference != 0,
            EvaluationView.Missing => row.Counted == 0,
            _ => true,
        };

        return viewMatches
            && (string.IsNullOrEmpty(c.Article)
                || row.ArticleName.Contains(c.Article, StringComparison.OrdinalIgnoreCase)
                || row.ManufacturerNumber?.Contains(c.Article, StringComparison.OrdinalIgnoreCase) == true)
            && (c.VendorId is not { } vendor || row.VendorId == vendor)
            && (c.CalculationFactor is not { } factor || row.CalculationFactor == factor)
            && (c.ValueBasis is not { } basis || row.ValueBasis == basis)
            && InRange(row.Stock, c.StockFrom, c.StockTo)
            && InRange(row.Counted, c.CountedFrom, c.CountedTo)
            && InRange(row.Difference, c.DifferenceFrom, c.DifferenceTo);
    }

    private static bool InRange(decimal value, decimal? from, decimal? to) => (from is null || value >= from) && (to is null || value <= to);

    private static EvaluationSummary Summarize(IReadOnlyCollection<EvaluationRow> rows) => new(
        rows.Count,
        Round(rows.Sum(r => r.CountedValue)),
        Round(rows.Sum(r => r.Stock * r.UnitValue)),
        Round(rows.Sum(r => r.Difference * r.UnitValue)));

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
