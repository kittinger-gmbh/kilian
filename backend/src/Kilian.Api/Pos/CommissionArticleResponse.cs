namespace Kilian.Api.Pos;

/// <summary>
/// One subcategory of "Kommissionsware" with its active articles (contract <c>CommissionGroup</c>, feature 017, FR-021 to FR-023): the
/// till's dialog shows one tile per group. Only groups with at least one active article are returned.
/// </summary>
public sealed record CommissionGroup(Guid Id, string Name, IReadOnlyList<CommissionArticle> Articles);

/// <summary>
/// One active commission article (contract <c>CommissionArticle</c>). <see cref="SellingPrice"/> is <c>null</c> when the cashier enters the
/// price ("freier Preis"); <see cref="CustomerDiscountEligible"/> follows the rule of "kein Kundenrabatt" for the article's category and its
/// parent (<see cref="Categories.CustomerDiscountRule"/>).
/// </summary>
public sealed record CommissionArticle(Guid Id, string Name, decimal? SellingPrice, bool CustomerDiscountEligible);
