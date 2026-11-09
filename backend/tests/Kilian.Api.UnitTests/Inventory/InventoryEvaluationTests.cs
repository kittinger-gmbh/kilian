// The API the implementer (T055) provides in backend/src/Kilian.Api/Inventory/InventoryEvaluation.cs, namespace Kilian.Api.Inventory.
// ValueBasis is the existing enum of InventoryBookingLine.cs. The file stays red until those types exist.
//
//   public enum EvaluationView { All, Differences, Missing }            // query view: all | differences | missing
//
//   public sealed record EvaluationArticle(Guid Id, string Name, string? ManufacturerNumber, bool IsActive,
//       Guid VendorId, string VendorName, decimal CalculationFactor, decimal? Valuation, decimal BuyingPrice);
//   public sealed record StockSum(Guid ArticleId, decimal Stock);                          // SUM(Delta) at min(now, CutoffAt); may be 0
//   public sealed record CountedSum(Guid ArticleId, decimal UnitValue, bool IsAdjusted, decimal Counted, decimal CountedValue); // per (valuation, adjusted)
//
//   public sealed record EvaluationCriteria(
//       EvaluationView View = EvaluationView.All,
//       string? Article = null, Guid? VendorId = null, decimal? CalculationFactor = null, ValueBasis? ValueBasis = null,
//       decimal? StockFrom = null, decimal? StockTo = null, decimal? CountedFrom = null, decimal? CountedTo = null,
//       decimal? DifferenceFrom = null, decimal? DifferenceTo = null);
//
//   public sealed record EvaluationRow(Guid ArticleId, string ArticleName, string? ManufacturerNumber, bool IsActive,
//       Guid VendorId, string VendorName, decimal CalculationFactor, decimal UnitValue, ValueBasis ValueBasis,
//       decimal Stock, decimal Counted, decimal Difference, decimal CountedValue);
//   public sealed record EvaluationSummary(int ArticleCount, decimal CountedValue, decimal StockValue, decimal DifferenceValue);
//   public sealed record EvaluationOptions(IReadOnlyList<(Guid Id, string Name)> Vendors, IReadOnlyList<decimal> CalculationFactors);
//   public sealed record EvaluationResult(IReadOnlyList<EvaluationRow> Rows, int Page, int PageCount, int MatchCount, int TotalCount,
//       EvaluationSummary Shown, EvaluationSummary All, EvaluationOptions Options);
//
//   public static class InventoryEvaluation
//   {
//       public const int PageSize = 50;
//       // Rows = union of the articles with a stock sum != 0 and the counted articles. Article data comes from `articles`
//       // (entries for articles not in the union are ignored). Returns the rows of `page` only.
//       public static EvaluationResult Compute(IReadOnlyList<EvaluationArticle> articles, IReadOnlyList<StockSum> stock,
//           IReadOnlyList<CountedSum> counted, EvaluationCriteria criteria, int page);
//       // Query refusals as (field, code): from > to on stockFrom / countedFrom / differenceFrom -> "invalidRange"
//       // (on the from field); article longer than 200 characters -> "tooLong"; page < 1 -> "outOfRange".
//       public static IReadOnlyList<(string Field, string Code)> Validate(EvaluationCriteria criteria, int page);
//   }
//
// Rules the tests pin:
// - UnitValue = Valuation ?? BuyingPrice; ValueBasis follows (a valuation of 0.00 is still a valuation).
// - Difference = Counted - Stock. CountedValue is passed through, never recomputed from UnitValue.
// - View differences: Difference != 0. View missing: Counted = 0.
// - Article filter: contained in the name or the manufacturer number, ignoring case. Vendor, factor and basis: equal.
//   Ranges: inclusive at both ends.
// - Sort: vendor name, then article name (ignoring case), then article id. Pages of PageSize; PageCount = max(1, ceil(MatchCount / PageSize)).
// - Summary: Shown over the rows after view and filters, All over every row. ArticleCount = rows; CountedValue = sum of
//   CountedValue; StockValue = sum of Stock * UnitValue; DifferenceValue = sum of Difference * UnitValue. Each is summed,
//   then rounded to two decimals, midpoint away from zero (as InventoryQuery does).
// - Options: distinct vendors (id, name) sorted by name and distinct factors ascending, over all rows, not only the shown ones.

namespace Kilian.Api.UnitTests.Inventory;

using Kilian.Api.Hosting;
using Kilian.Api.Inventory;

/// <summary>The evaluation of a count (US5, research R7, data-model "Derived values"): rows, view and filters, sort and paging,
/// summaries and options as pure functions over in-memory rows.</summary>
public sealed class InventoryEvaluationTests
{
    private sealed record Vendor(Guid Id, string Name, decimal Factor);

    private static readonly Vendor Alpha = new(Id(900), "Alpha", 2.5m);
    private static readonly Vendor Beta = new(Id(901), "Beta", 3m);

    /// <summary>One line of the test scenario: the article, its stock sum and its counted sums (no entries when <c>Counted</c> is 0).</summary>
    private sealed record Line(EvaluationArticle Article, decimal Stock = 0, decimal Counted = 0, decimal CountedValue = 0);

    private static Guid Id(int number) => new($"00000000-0000-0000-0000-{number:D12}");

    private static EvaluationArticle Article(
        int number,
        string name = "Artikel",
        Vendor? vendor = null,
        decimal? valuation = null,
        decimal buyingPrice = 4m,
        string? manufacturerNumber = null,
        bool isActive = true,
        string[]? eans = null)
    {
        var owner = vendor ?? Alpha;
        return new EvaluationArticle(Id(number), name, manufacturerNumber, isActive, owner.Id, owner.Name, owner.Factor, valuation, buyingPrice, eans ?? []);
    }

    private static EvaluationResult Evaluate(IEnumerable<Line> lines, EvaluationCriteria? criteria = null, int page = 1)
    {
        var list = lines.ToList();
        return InventoryEvaluation.Compute(
            list.Select(l => l.Article).ToList(),
            list.Select(l => new StockSum(l.Article.Id, l.Stock)).ToList(),
            list.Where(l => l.Counted != 0).Select(l => new CountedSum(l.Article.Id, l.CountedValue / l.Counted, false, l.Counted, l.CountedValue)).ToList(),
            criteria ?? new EvaluationCriteria(),
            page);
    }

    /// <summary>The article ids of the rows, sorted, so that a test compares the set and not the order.</summary>
    private static Guid[] Ids(EvaluationResult result) => result.Rows.Select(r => r.ArticleId).OrderBy(id => id).ToArray();

    private static Dictionary<Guid, EvaluationRow> ById(EvaluationResult result) => result.Rows.ToDictionary(r => r.ArticleId);

    // ------------------------------------------------------------------ rows

    [Fact]
    public void Valuations_GroupTheEntriesByValuationAndAdjustment_NotAdjustedFirst_ThenByUnitValueDescending()
    {
        var article = Article(1, eans: ["4006381333931", "40170725"]);
        var counted = new[]
        {
            new CountedSum(article.Id, 3m, true, 1m, 3m),
            new CountedSum(article.Id, 4m, false, 2m, 8m),
            new CountedSum(article.Id, 5m, true, 4m, 20m),
            new CountedSum(article.Id, 4m, false, 1m, 4m),
            new CountedSum(article.Id, 4m, true, 1m, 4m),
        };

        var row = Assert.Single(InventoryEvaluation.Rows([article], [new StockSum(article.Id, 10m)], counted));

        Assert.Equal(
            [(4m, false, 3m, 12m), (5m, true, 4m, 20m), (4m, true, 1m, 4m), (3m, true, 1m, 3m)],
            row.Valuations.Select(v => (v.UnitValue, v.IsAdjusted, v.Counted, v.CountedValue)).ToArray());
        Assert.Equal(9m, row.Counted);
        Assert.Equal(row.Counted, row.Valuations.Sum(v => v.Counted));
        Assert.Equal(row.CountedValue, row.Valuations.Sum(v => v.CountedValue));
        Assert.Equal(-1m, row.Difference);
        Assert.Equal(["4006381333931", "40170725"], row.Eans);
    }

    [Fact]
    public void Valuations_AreEmpty_ForAnArticleWithStockButNoEntries()
    {
        var article = Article(1);

        var row = Assert.Single(InventoryEvaluation.Rows([article], [new StockSum(article.Id, 2m)], []));

        Assert.Empty(row.Valuations);
        Assert.Empty(row.Eans);
    }

    [Fact]
    public void Rows_AreTheUnion_OfArticlesWithStock_AndArticlesCounted()
    {
        var result = Evaluate([
            new Line(Article(1, "Lagerware"), Stock: 3),
            new Line(Article(2, "Nichts"), Stock: 0),
            new Line(Article(3, "Nur gezaehlt"), Counted: 2, CountedValue: 4m),
        ]);

        Assert.Equal(new[] { Id(1), Id(3) }, Ids(result));
        Assert.Equal(2, result.TotalCount);
    }

    [Fact]
    public void NegativeStock_IsARow_AndTheDifferenceIsAgainstIt()
    {
        var result = Evaluate([new Line(Article(1), Stock: -2)]);

        var row = Assert.Single(result.Rows);
        Assert.Equal(-2m, row.Stock);
        Assert.Equal(0m, row.Counted);
        Assert.Equal(2m, row.Difference);
    }

    [Fact]
    public void Difference_IsCounted_MinusStock()
    {
        var result = Evaluate([
            new Line(Article(1, "Weniger"), Stock: 5, Counted: 3, CountedValue: 9m),
            new Line(Article(2, "Mehr"), Stock: 1, Counted: 4, CountedValue: 12m),
        ]);

        var rows = ById(result);
        Assert.Equal(-2m, rows[Id(1)].Difference);
        Assert.Equal(3m, rows[Id(2)].Difference);
    }

    [Fact]
    public void CountedValue_IsTheSumOfTheEntries_NotTheCountTimesTheCurrentUnitValue()
    {
        // Two pieces were counted at 1.00 and 3.00; the article's valuation has been 5.00 since.
        var result = Evaluate([new Line(Article(1, valuation: 5m), Counted: 2, CountedValue: 4m)]);

        var row = Assert.Single(result.Rows);
        Assert.Equal(2m, row.Counted);
        Assert.Equal(5m, row.UnitValue);
        Assert.Equal(4m, row.CountedValue);
    }

    [Fact]
    public void UnitValue_IsTheValuation_WhenSet_EvenZero_OtherwiseTheBuyingPrice()
    {
        var result = Evaluate([
            new Line(Article(1, "Bewertet", valuation: 2.5m, buyingPrice: 4m), Stock: 1),
            new Line(Article(2, "Null bewertet", valuation: 0m, buyingPrice: 4m), Stock: 1),
            new Line(Article(3, "Ohne Bewertung", valuation: null, buyingPrice: 4m), Stock: 1),
        ]);

        var rows = ById(result);
        Assert.Equal((2.5m, ValueBasis.Valuation), (rows[Id(1)].UnitValue, rows[Id(1)].ValueBasis));
        Assert.Equal((0m, ValueBasis.Valuation), (rows[Id(2)].UnitValue, rows[Id(2)].ValueBasis));
        Assert.Equal((4m, ValueBasis.BuyingPrice), (rows[Id(3)].UnitValue, rows[Id(3)].ValueBasis));
    }

    [Fact]
    public void Row_CarriesTheArticleAndTheVendor()
    {
        var result = Evaluate([new Line(Article(1, "Adventskranz", vendor: Beta, manufacturerNumber: "AK-7", isActive: false), Stock: 1)]);

        var row = Assert.Single(result.Rows);
        Assert.Equal(Id(1), row.ArticleId);
        Assert.Equal("Adventskranz", row.ArticleName);
        Assert.Equal("AK-7", row.ManufacturerNumber);
        Assert.False(row.IsActive);
        Assert.Equal(Beta.Id, row.VendorId);
        Assert.Equal("Beta", row.VendorName);
        Assert.Equal(3m, row.CalculationFactor);
    }

    // ------------------------------------------------------------------ view

    [Fact]
    public void ViewDifferences_HidesRowsWithADifferenceOfZero()
    {
        var lines = new[]
        {
            new Line(Article(1, "Gleich"), Stock: 2, Counted: 2, CountedValue: 2m),
            new Line(Article(2, "Fehlt"), Stock: 1),
        };

        var all = Evaluate(lines);
        var differences = Evaluate(lines, new EvaluationCriteria(View: EvaluationView.Differences));

        Assert.Equal(2, all.MatchCount);
        Assert.Equal(1, differences.MatchCount);
        Assert.Equal(2, differences.TotalCount);
        Assert.Equal(new[] { Id(2) }, Ids(differences));
    }

    [Fact]
    public void ViewMissing_KeepsRowsWithCountedZero_Only()
    {
        var result = Evaluate(
            [
                new Line(Article(1, "Nicht gezaehlt"), Stock: 3),
                new Line(Article(2, "Teilweise"), Stock: 2, Counted: 1, CountedValue: 1m),
                new Line(Article(3, "Nur gezaehlt"), Counted: 2, CountedValue: 2m),
            ],
            new EvaluationCriteria(View: EvaluationView.Missing));

        Assert.Equal(new[] { Id(1) }, Ids(result));
        Assert.Equal(1, result.MatchCount);
        Assert.Equal(3, result.TotalCount);
    }

    [Fact]
    public void ViewAll_KeepsEveryRow()
    {
        var lines = new[]
        {
            new Line(Article(1), Stock: 2, Counted: 2, CountedValue: 2m),
            new Line(Article(2), Stock: 1),
        };

        var result = Evaluate(lines, new EvaluationCriteria(View: EvaluationView.All));

        Assert.Equal(2, result.MatchCount);
        Assert.Equal(result.TotalCount, result.MatchCount);
    }

    // ------------------------------------------------------------------ filters

    [Fact]
    public void ArticleFilter_MatchesNameOrManufacturerNumber_IgnoringCase()
    {
        var lines = new[]
        {
            new Line(Article(1, "Stumpenkerze rot", manufacturerNumber: "SK-100"), Stock: 1),
            new Line(Article(2, "Adventskranz", manufacturerNumber: "AK-7"), Stock: 1),
            new Line(Article(3, "Kerzenhalter", manufacturerNumber: null), Stock: 1),
        };

        Assert.Equal(new[] { Id(1), Id(3) }, Ids(Evaluate(lines, new EvaluationCriteria(Article: "KERZE"))));
        Assert.Equal(new[] { Id(1) }, Ids(Evaluate(lines, new EvaluationCriteria(Article: "sk-1"))));
        Assert.Equal(new[] { Id(2) }, Ids(Evaluate(lines, new EvaluationCriteria(Article: "kranz"))));
        Assert.Equal(new[] { Id(2) }, Ids(Evaluate(lines, new EvaluationCriteria(Article: "ak-7"))));
    }

    [Fact]
    public void VendorFilter_KeepsTheVendor()
    {
        var lines = new[]
        {
            new Line(Article(1, vendor: Alpha), Stock: 1),
            new Line(Article(2, vendor: Beta), Stock: 1),
        };

        Assert.Equal(new[] { Id(2) }, Ids(Evaluate(lines, new EvaluationCriteria(VendorId: Beta.Id))));
    }

    [Fact]
    public void CalculationFactorFilter_KeepsTheFactor()
    {
        var lines = new[]
        {
            new Line(Article(1, vendor: Alpha), Stock: 1),
            new Line(Article(2, vendor: Beta), Stock: 1),
        };

        Assert.Equal(new[] { Id(2) }, Ids(Evaluate(lines, new EvaluationCriteria(CalculationFactor: 3m))));
    }

    [Fact]
    public void ValueBasisFilter_KeepsTheBasis()
    {
        var lines = new[]
        {
            new Line(Article(1, valuation: 2m), Stock: 1),
            new Line(Article(2, valuation: null), Stock: 1),
        };

        Assert.Equal(new[] { Id(2) }, Ids(Evaluate(lines, new EvaluationCriteria(ValueBasis: ValueBasis.BuyingPrice))));
        Assert.Equal(new[] { Id(1) }, Ids(Evaluate(lines, new EvaluationCriteria(ValueBasis: ValueBasis.Valuation))));
    }

    [Fact]
    public void RangeFilters_AreInclusive_AtBothEnds()
    {
        // Stock 1..5 with nothing counted: the difference is -stock.
        var stockLines = Enumerable.Range(1, 5).Select(n => new Line(Article(n), Stock: n)).ToList();
        Assert.Equal(new[] { Id(2), Id(3), Id(4) }, Ids(Evaluate(stockLines, new EvaluationCriteria(StockFrom: 2, StockTo: 4))));

        // Nothing in stock, counted 1..5: the difference equals the counted quantity.
        var countedLines = Enumerable.Range(1, 5).Select(n => new Line(Article(n), Counted: n, CountedValue: n)).ToList();
        Assert.Equal(new[] { Id(2), Id(3), Id(4) }, Ids(Evaluate(countedLines, new EvaluationCriteria(CountedFrom: 2, CountedTo: 4))));
        Assert.Equal(new[] { Id(2), Id(3), Id(4) }, Ids(Evaluate(countedLines, new EvaluationCriteria(DifferenceFrom: 2, DifferenceTo: 4))));
    }

    [Fact]
    public void Filters_Combine_WithAnd()
    {
        var lines = new[]
        {
            new Line(Article(1, vendor: Alpha), Stock: 1, Counted: 1, CountedValue: 1m),
            new Line(Article(2, vendor: Beta), Stock: 1, Counted: 1, CountedValue: 1m),
            new Line(Article(3, vendor: Beta), Stock: 2, Counted: 1, CountedValue: 1m),
        };

        var result = Evaluate(lines, new EvaluationCriteria(View: EvaluationView.Differences, VendorId: Beta.Id));

        Assert.Equal(new[] { Id(3) }, Ids(result));
        Assert.Equal(1, result.MatchCount);
        Assert.Equal(3, result.TotalCount);
    }

    // ------------------------------------------------------------------ validation

    [Fact]
    public void Validate_ReversedRanges_AreInvalidRange_OnTheFromField()
    {
        var errors = InventoryEvaluation.Validate(
            new EvaluationCriteria(StockFrom: 5m, StockTo: 3m, CountedFrom: 4m, CountedTo: 1m, DifferenceFrom: 2m, DifferenceTo: -2m), 1);

        Assert.Equal(new[] { ("stockFrom", "invalidRange"), ("countedFrom", "invalidRange"), ("differenceFrom", "invalidRange") }, errors);
    }

    [Fact]
    public void Validate_EqualBounds_AreAllowed()
    {
        Assert.Empty(InventoryEvaluation.Validate(new EvaluationCriteria(StockFrom: 3m, StockTo: 3m), 1));
    }

    [Fact]
    public void Validate_ArticleFilter_LongerThan200Characters_IsTooLong()
    {
        Assert.Equal(new[] { ("article", "tooLong") }, InventoryEvaluation.Validate(new EvaluationCriteria(Article: new string('x', 201)), 1));
        Assert.Empty(InventoryEvaluation.Validate(new EvaluationCriteria(Article: new string('x', 200)), 1));
    }

    [Fact]
    public void Validate_PageBelowOne_IsOutOfRange()
    {
        Assert.Equal(new[] { ("page", "outOfRange") }, InventoryEvaluation.Validate(new EvaluationCriteria(), 0));
    }

    // ------------------------------------------------------------------ sort

    [Fact]
    public void Rows_SortByVendorName_ThenArticleName_ThenId()
    {
        var result = Evaluate([
            new Line(Article(3, "Kerze", vendor: Beta), Stock: 1),
            new Line(Article(2, "Zapfen", vendor: Alpha), Stock: 1),
            new Line(Article(5, "Same", vendor: Alpha), Stock: 1),
            new Line(Article(1, "Apfel", vendor: Alpha), Stock: 1),
            new Line(Article(4, "Same", vendor: Alpha), Stock: 1),
        ]);

        Assert.Equal(new[] { Id(1), Id(4), Id(5), Id(2), Id(3) }, result.Rows.Select(r => r.ArticleId));
    }

    // ------------------------------------------------------------------ paging

    [Fact]
    public void Pages_HoldPageSizeRows_AndCountTheMatches()
    {
        Assert.Equal(50, InventoryEvaluation.PageSize);

        var lines = Enumerable.Range(1, 120).Select(n => new Line(Article(n, $"Artikel {n:D3}"), Stock: 1)).ToList();

        var first = Evaluate(lines, page: 1);
        var second = Evaluate(lines, page: 2);
        var third = Evaluate(lines, page: 3);

        Assert.Equal(50, first.Rows.Count);
        Assert.Equal(50, second.Rows.Count);
        Assert.Equal(20, third.Rows.Count);
        Assert.Equal(3, third.Page);
        Assert.Equal(3, third.PageCount);
        Assert.Equal(120, third.MatchCount);
        Assert.Equal(120, third.TotalCount);
        Assert.Equal("Artikel 051", second.Rows[0].ArticleName);
        Assert.Equal("Artikel 101", third.Rows[0].ArticleName);
    }

    [Fact]
    public void NoRows_IsOnePageWithNoRows_AndZeroSummaries()
    {
        var result = Evaluate([]);

        Assert.Empty(result.Rows);
        Assert.Equal(1, result.PageCount);
        Assert.Equal(0, result.MatchCount);
        Assert.Equal(0, result.TotalCount);
        Assert.Equal(new EvaluationSummary(0, 0m, 0m, 0m), result.Shown);
        Assert.Equal(new EvaluationSummary(0, 0m, 0m, 0m), result.All);
    }

    // ------------------------------------------------------------------ summary

    [Fact]
    public void Summary_Shown_IsOverTheFilteredRows_All_IsOverEveryRow()
    {
        var lines = new[]
        {
            // Difference 0: value 4.00 per piece, two counted (8.00), stock value 8.00.
            new Line(Article(1, "Gleich", valuation: 4m), Stock: 2, Counted: 2, CountedValue: 8m),
            // Difference -2 at 2.00: stock value 6.00, difference value -4.00, counted value 2.00.
            new Line(Article(2, "Fehlt", valuation: 2m), Stock: 3, Counted: 1, CountedValue: 2m),
        };

        var result = Evaluate(lines, new EvaluationCriteria(View: EvaluationView.Differences));

        Assert.Equal(new EvaluationSummary(1, 2m, 6m, -4m), result.Shown);
        Assert.Equal(new EvaluationSummary(2, 10m, 14m, -4m), result.All);
    }

    [Fact]
    public void Summary_IsRoundedToTwoDecimals_MidpointAwayFromZero()
    {
        // 0.125 pieces at 1.00: the stock value is 0.125, rounded away from zero to 0.13.
        var result = Evaluate([new Line(Article(1, valuation: 1m), Stock: 0.125m)]);

        Assert.Equal(0.13m, result.All.StockValue);
        Assert.Equal(-0.13m, result.All.DifferenceValue);
    }

    // ------------------------------------------------------------------ options

    [Fact]
    public void Options_ListTheVendorsAndFactors_OfAllRows_NotOnlyTheShown()
    {
        var lines = new[]
        {
            // Hidden by the view: difference 0, but its vendor and factor still count as options.
            new Line(Article(1, "Eins", vendor: Beta), Stock: 1, Counted: 1, CountedValue: 1m),
            new Line(Article(2, "Zwei", vendor: Alpha), Stock: 2),
        };

        var result = Evaluate(lines, new EvaluationCriteria(View: EvaluationView.Differences));

        Assert.Equal(1, result.MatchCount);
        Assert.Equal(new[] { (Alpha.Id, "Alpha"), (Beta.Id, "Beta") }, result.Options.Vendors);
        Assert.Equal(new[] { 2.5m, 3m }, result.Options.CalculationFactors);
    }

    // ------------------------------------------------------------------ sort (feature 008)

    private static string[] Names(EvaluationResult result) => result.Rows.Select(r => r.ArticleName).ToArray();

    private static EvaluationCriteria Sorted(EvaluationSortKey key, SortDirection direction = SortDirection.Asc) =>
        new() { Sort = key, Direction = direction };

    [Fact]
    public void Sort_Text_UsesGermanRules_IgnoringCapitalisation()
    {
        var lines = new[]
        {
            new Line(Article(1, "Zebra"), Stock: 1),
            new Line(Article(2, "Ärmel"), Stock: 1),
            new Line(Article(3, "anker"), Stock: 1),
        };

        Assert.Equal(["anker", "Ärmel", "Zebra"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Article))));
        Assert.Equal(["Zebra", "Ärmel", "anker"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Article, SortDirection.Desc))));
    }

    [Fact]
    public void Sort_Vendor_OrdersByVendorName_ThenTheDefaultOrder()
    {
        var lines = new[]
        {
            new Line(Article(1, "B", Beta), Stock: 1),
            new Line(Article(2, "D", Alpha), Stock: 1),
            new Line(Article(3, "A", Beta), Stock: 1),
            new Line(Article(4, "C", Alpha), Stock: 1),
        };

        Assert.Equal(["C", "D", "A", "B"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Vendor))));
        // Ties keep the default order (article name ascending) in both directions.
        Assert.Equal(["A", "B", "C", "D"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Vendor, SortDirection.Desc))));
    }

    [Fact]
    public void Sort_Numbers_OrderByValue_Signed()
    {
        var lines = new[]
        {
            new Line(Article(1, "zehn"), Stock: 10, Counted: 1, CountedValue: 4m),
            new Line(Article(2, "neun"), Stock: 9, Counted: 20, CountedValue: 80m),
            new Line(Article(3, "minus"), Stock: -5, Counted: 2, CountedValue: 8m),
        };

        Assert.Equal(["minus", "neun", "zehn"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Stock))));
        Assert.Equal(["neun", "minus", "zehn"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Counted, SortDirection.Desc))));
        // Differences: zehn -9, neun +11, minus +7.
        Assert.Equal(["zehn", "minus", "neun"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Difference))));
    }

    [Fact]
    public void Sort_Value_UsesTheUnitValue_NotTheBasis()
    {
        var lines = new[]
        {
            new Line(Article(1, "Bewertet", valuation: 9m, buyingPrice: 1m), Stock: 1),
            new Line(Article(2, "Einkauf", valuation: null, buyingPrice: 5m), Stock: 1),
            new Line(Article(3, "Null", valuation: 0m, buyingPrice: 7m), Stock: 1),
        };

        Assert.Equal(["Null", "Einkauf", "Bewertet"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Value))));
    }

    [Fact]
    public void Sort_Factor_OrdersByTheCalculationFactor()
    {
        var lines = new[]
        {
            new Line(Article(1, "Beta-Artikel", Beta), Stock: 1),
            new Line(Article(2, "Alpha-Artikel", Alpha), Stock: 1),
        };

        Assert.Equal(["Beta-Artikel", "Alpha-Artikel"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Factor, SortDirection.Desc))));
    }

    [Fact]
    public void Sort_EqualValues_FallBackToTheDefaultOrder()
    {
        var lines = new[]
        {
            new Line(Article(3, "C"), Stock: 5),
            new Line(Article(1, "A"), Stock: 5),
            new Line(Article(2, "B"), Stock: 5),
        };

        Assert.Equal(["A", "B", "C"], Names(Evaluate(lines, Sorted(EvaluationSortKey.Stock, SortDirection.Desc))));
    }

    [Fact]
    public void Sort_IsAppliedBeforePaging_AndCombinesWithTheViewAndFilters()
    {
        var lines = Enumerable.Range(1, 120)
            .Select(i => new Line(Article(i, $"Artikel {i:D3}"), Stock: i, Counted: i % 2 == 0 ? 0 : 1, CountedValue: i % 2 == 0 ? 0 : 1m))
            .ToList();

        var firstOfSecondPage = Evaluate(lines, Sorted(EvaluationSortKey.Stock, SortDirection.Desc), page: 2);
        var missing = Evaluate(lines, new EvaluationCriteria(EvaluationView.Missing) { Sort = EvaluationSortKey.Stock, Direction = SortDirection.Desc });

        // Descending by stock: 120, 119, ... so row 1 of page 2 is the 51st: stock 70.
        Assert.Equal("Artikel 070", firstOfSecondPage.Rows[0].ArticleName);
        Assert.Equal(60, missing.MatchCount);
        Assert.Equal("Artikel 120", missing.Rows[0].ArticleName);
    }

    [Fact]
    public void WithoutSort_TheOrderIsVendorThenArticleName()
    {
        var lines = new[]
        {
            new Line(Article(1, "B", Beta), Stock: 1),
            new Line(Article(2, "A", Beta), Stock: 1),
            new Line(Article(3, "C", Alpha), Stock: 1),
        };

        Assert.Equal(["C", "A", "B"], Names(Evaluate(lines)));
    }
}
