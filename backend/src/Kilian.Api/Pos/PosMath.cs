namespace Kilian.Api.Pos;

/// <summary>The tax of a gross amount: the tax and the net amount (<c>Net = Gross − Tax</c>).</summary>
public readonly record struct TaxSplit(decimal Tax, decimal Net);

/// <summary>
/// Money arithmetic of the point of sale (research R7, FR-017a, FR-021, FR-025, FR-032). Pure and static; euros as <c>decimal</c> with two
/// decimals, rounding half away from zero. The server recomputes every amount with these functions and ignores client totals.
/// The frontend twin <c>posMath.ts</c> shares the vectors of <c>backend/tests/Fixtures/pos-math.json</c>.
/// </summary>
/// <remarks>Stub: the implementation follows with the Sonnet task T012; until then every function throws.</remarks>
public static class PosMath
{
    /// <summary>Line amount: <c>count × unitPrice</c> rounded to cents, half away from zero (FR-017a).</summary>
    public static decimal LineAmount(decimal count, decimal unitPrice) => throw new NotImplementedException();

    /// <summary>
    /// Line total before the transaction discount: the line amount minus <c>sign(count) × lineDiscount</c>, so a return's discount
    /// reduces the refund in the same way (sign-aware).
    /// </summary>
    public static decimal LineTotal(decimal count, decimal unitPrice, decimal lineDiscount) => throw new NotImplementedException();

    /// <summary>Percent discount of a subtotal: <c>subtotal × percent / 100</c> rounded to cents, half away from zero.</summary>
    public static decimal PercentDiscount(decimal subtotal, decimal percent) => throw new NotImplementedException();

    /// <summary>
    /// Distributes a transaction discount over the line totals (largest remainder in whole cents, FR-021): each share is the floor of
    /// <c>discount × lineTotal / subtotal</c>, the missing cents go one each to the largest fractions, ties to the first line in basket
    /// order. Shares sum exactly to <paramref name="discount"/>, are never negative and never more than one cent off the exact share.
    /// </summary>
    public static IReadOnlyList<decimal> Distribute(IReadOnlyList<decimal> lineTotals, decimal discount) => throw new NotImplementedException();

    /// <summary>Tax contained in a gross amount for a rate in percent: <c>tax = gross × r / (100 + r)</c> rounded to cents (FR-032).</summary>
    public static TaxSplit TaxFromGross(decimal gross, decimal ratePercent) => throw new NotImplementedException();

    /// <summary>
    /// Quick selects of the payment step (FR-025): the total itself first, then the note values 5, 10, 20, 50 and 100 euros that are
    /// strictly greater than the total; at most five entries, duplicates dropped.
    /// </summary>
    public static IReadOnlyList<decimal> QuickSelects(decimal total) => throw new NotImplementedException();
}
