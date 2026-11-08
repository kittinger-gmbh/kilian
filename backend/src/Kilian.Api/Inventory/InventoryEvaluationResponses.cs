namespace Kilian.Api.Inventory;

/// <summary>The <c>article</c> of an evaluation row.</summary>
public sealed record EvaluationArticleRef(Guid Id, string Name, string? ManufacturerNumber, bool IsActive, IReadOnlyList<string> Eans);

/// <summary>The <c>vendor</c> of an evaluation row; the id is <c>null</c> only for frozen rows without a vendor snapshot.</summary>
public sealed record EvaluationVendorRef(Guid? Id, string Name);

/// <summary>One valuation group of an evaluation row: not adjusted first, then adjusted, each by unit value descending; the counts sum to the row's <c>counted</c>.</summary>
public sealed record EvaluationValuationResponse(decimal UnitValue, bool IsAdjusted, decimal Counted, decimal CountedValue);

/// <summary>The <c>EvaluationRow</c> schema (registered under that name in <c>OpenApiExtensions</c>).</summary>
public sealed record EvaluationRowResponse(
    EvaluationArticleRef Article,
    EvaluationVendorRef Vendor,
    decimal CalculationFactor,
    decimal UnitValue,
    string ValueBasis,
    decimal Stock,
    decimal Counted,
    decimal Difference,
    decimal CountedValue,
    IReadOnlyList<EvaluationValuationResponse> Valuations);

/// <summary>A vendor of the filter options.</summary>
public sealed record EvaluationVendorOption(Guid Id, string Name);

/// <summary>The <c>options</c> of the evaluation.</summary>
public sealed record EvaluationOptionsResponse(IReadOnlyList<EvaluationVendorOption> Vendors, IReadOnlyList<decimal> CalculationFactors);

/// <summary>The <c>summary</c> of the evaluation.</summary>
public sealed record EvaluationSummaries(EvaluationSummary Shown, EvaluationSummary All);

/// <summary>The <c>InventoryEvaluation</c> schema (registered under that name in <c>OpenApiExtensions</c>).</summary>
public sealed record InventoryEvaluationResponse(
    IReadOnlyList<EvaluationRowResponse> Rows,
    int Page,
    int PageSize,
    int PageCount,
    int MatchCount,
    int TotalCount,
    DateTimeOffset StockAt,
    bool StockIsCurrent,
    bool Frozen,
    EvaluationSummaries Summary,
    EvaluationOptionsResponse Options)
{
    public static string BasisName(ValueBasis basis) => basis == ValueBasis.Valuation ? "valuation" : "buyingPrice";

    public static InventoryEvaluationResponse From(EvaluationResult result, DateTimeOffset stockAt, bool stockIsCurrent, bool frozen) => new(
        result.Rows.Select(r => new EvaluationRowResponse(
            new EvaluationArticleRef(r.ArticleId, r.ArticleName, r.ManufacturerNumber, r.IsActive, r.Eans),
            new EvaluationVendorRef(r.VendorId == Guid.Empty ? null : r.VendorId, r.VendorName),
            r.CalculationFactor,
            r.UnitValue,
            BasisName(r.ValueBasis),
            r.Stock,
            r.Counted,
            r.Difference,
            decimal.Round(r.CountedValue, 2, MidpointRounding.AwayFromZero),
            r.Valuations.Select(v => new EvaluationValuationResponse(v.UnitValue, v.IsAdjusted, v.Counted, decimal.Round(v.CountedValue, 2, MidpointRounding.AwayFromZero))).ToList())).ToList(),
        result.Page,
        InventoryEvaluation.PageSize,
        result.PageCount,
        result.MatchCount,
        result.TotalCount,
        stockAt,
        stockIsCurrent,
        frozen,
        new EvaluationSummaries(result.Shown, result.All),
        new EvaluationOptionsResponse(
            result.Options.Vendors.Where(v => v.Id != Guid.Empty).Select(v => new EvaluationVendorOption(v.Id, v.Name)).ToList(),
            result.Options.CalculationFactors));
}
