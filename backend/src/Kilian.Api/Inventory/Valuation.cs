using Kilian.Api.Articles;

namespace Kilian.Api.Inventory;

/// <summary>The valuation rules of the count (research R6). Later tasks add the revaluation of open runs.</summary>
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
}
