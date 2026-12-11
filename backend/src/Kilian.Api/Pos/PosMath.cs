namespace Kilian.Api.Pos;

/// <summary>The tax of a gross amount: the tax and the net amount (<c>Net = Gross − Tax</c>).</summary>
public readonly record struct TaxSplit(decimal Tax, decimal Net);

/// <summary>
/// Money arithmetic of the point of sale (research R7, FR-017a, FR-021, FR-025, FR-032). Pure and static; euros as <c>decimal</c> with two
/// decimals, rounding half away from zero. The server recomputes every amount with these functions and ignores client totals.
/// The frontend twin <c>posMath.ts</c> shares the vectors of <c>backend/tests/Fixtures/pos-math.json</c>.
/// </summary>
public static class PosMath
{
    /// <summary>Line amount: <c>count × unitPrice</c> rounded to cents, half away from zero (FR-017a).</summary>
    public static decimal LineAmount(decimal count, decimal unitPrice) => Round(count * unitPrice);

    /// <summary>
    /// Line total before the transaction discount: the line amount minus <c>sign(count) × lineDiscount</c>, so a return's discount
    /// reduces the refund in the same way (sign-aware).
    /// </summary>
    public static decimal LineTotal(decimal count, decimal unitPrice, decimal lineDiscount) =>
        LineAmount(count, unitPrice) - Math.Sign(count) * lineDiscount;

    /// <summary>Percent discount of a subtotal: <c>subtotal × percent / 100</c> rounded to cents, half away from zero.</summary>
    public static decimal PercentDiscount(decimal subtotal, decimal percent) => Round(subtotal * percent / 100m);

    /// <summary>
    /// Percent line discount (feature 015, FR-027, FR-027b): <c>|line amount| × percent / 100</c> rounded to cents, half away from zero, positive
    /// also for a return line. The vectors of <c>pos-math.json</c> (percentLineDiscount) define it.
    /// </summary>
    public static decimal LinePercentDiscount(decimal count, decimal unitPrice, decimal percent) =>
        Round(Math.Abs(LineAmount(count, unitPrice)) * percent / 100m);

    /// <summary>
    /// Distributes a transaction discount over the line totals (largest remainder in whole cents, FR-021): each share is the floor of
    /// <c>discount × lineTotal / subtotal</c>, the missing cents go one each to the largest fractions, ties to the first line in basket
    /// order. Shares sum exactly to <paramref name="discount"/>, are never negative and never more than one cent off the exact share.
    /// </summary>
    public static IReadOnlyList<decimal> Distribute(IReadOnlyList<decimal> lineTotals, decimal discount)
    {
        var cents = lineTotals.Select(ToCents).ToArray();
        var subtotal = cents.Sum();
        var discountCents = ToCents(discount);
        var shares = new long[cents.Length];
        if (subtotal <= 0 || discountCents == 0)
        {
            return shares.Select(FromCents).ToArray();
        }

        var fractions = new long[cents.Length];
        long distributed = 0;
        for (var i = 0; i < cents.Length; i++)
        {
            var product = System.Numerics.BigInteger.Multiply(discountCents, cents[i]);
            shares[i] = (long)(product / subtotal);
            fractions[i] = (long)(product % subtotal);
            distributed += shares[i];
        }

        var missing = discountCents - distributed;
        foreach (var index in Enumerable.Range(0, cents.Length).OrderByDescending(i => fractions[i]).ThenBy(i => i).Take((int)missing))
        {
            shares[index]++;
        }

        return shares.Select(FromCents).ToArray();
    }

    /// <summary>Tax contained in a gross amount for a rate in percent: <c>tax = gross × r / (100 + r)</c> rounded to cents (FR-032).</summary>
    public static TaxSplit TaxFromGross(decimal gross, decimal ratePercent)
    {
        var tax = Round(gross * ratePercent / (100m + ratePercent));
        return new TaxSplit(tax, gross - tax);
    }

    /// <summary>
    /// Quick selects of the payment step (FR-025): the total itself first, then the note values 5, 10, 20, 50 and 100 euros that are
    /// strictly greater than the total; at most five entries, duplicates dropped.
    /// </summary>
    public static IReadOnlyList<decimal> QuickSelects(decimal total)
    {
        var result = new List<decimal> { total };
        foreach (var note in Notes)
        {
            if (note > total && result.Count < 5)
            {
                result.Add(note);
            }
        }

        return result;
    }

    private static readonly decimal[] Notes = [5m, 10m, 20m, 50m, 100m];

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static long ToCents(decimal euros) => (long)Math.Round(euros * 100m, 0, MidpointRounding.AwayFromZero);

    private static decimal FromCents(long cents) => cents / 100m;
}
