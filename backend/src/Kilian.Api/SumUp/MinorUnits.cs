namespace Kilian.Api.SumUp;

/// <summary>Euro amounts to SumUp minor units (cents) and back (research R2). Money stays <c>decimal</c> euros in KILIAN.</summary>
public static class MinorUnits
{
    /// <summary>The number of minor units of EUR.</summary>
    public const int EuroMinorUnit = 2;

    /// <summary>Converts a positive euro amount with at most two decimals to cents.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The amount is zero or negative.</exception>
    /// <exception cref="ArgumentException">The amount has more than two decimals.</exception>
    public static long ToCents(decimal euros)
    {
        if (euros <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(euros), euros, "The amount must be positive.");
        }

        if (decimal.Round(euros, EuroMinorUnit) != euros)
        {
            throw new ArgumentException("The amount may have at most two decimals.", nameof(euros));
        }

        return (long)(euros * 100m);
    }

    /// <summary>The euro amount of a SumUp value in minor units (<c>minor_unit</c> must be 2).</summary>
    public static decimal FromSumUp(long value, int minorUnit)
    {
        if (minorUnit != EuroMinorUnit)
        {
            throw new ArgumentOutOfRangeException(nameof(minorUnit), minorUnit, "Only EUR with two minor units is supported.");
        }

        return value / 100m;
    }

    /// <summary>The euro amount of a SumUp decimal amount (transactions); at most two decimals.</summary>
    /// <exception cref="ArgumentException">The amount has more than two decimals.</exception>
    public static decimal FromSumUp(decimal amount)
    {
        if (decimal.Round(amount, EuroMinorUnit) != amount)
        {
            throw new ArgumentException("The amount may have at most two decimals.", nameof(amount));
        }

        return amount;
    }
}
