using System.Security.Cryptography;

namespace Kilian.Api.CardTerminals;

/// <summary>The 4-digit menu PIN of a card terminal (research R3).</summary>
public static class MenuPin
{
    private const uint Range = 10_000;

    // Largest multiple of Range that fits in a uint: draws at or above it are discarded so every PIN is equally likely.
    private const uint Limit = uint.MaxValue - (uint.MaxValue % Range);

    /// <summary>Draws a 4-digit PIN that is not on the deny list and not the previous PIN.</summary>
    public static string Generate(string? previous, RandomNumberGenerator rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        var buffer = new byte[4];
        while (true)
        {
            rng.GetBytes(buffer);
            var value = BitConverter.ToUInt32(buffer, 0);
            if (value >= Limit)
            {
                continue;
            }

            var pin = (value % Range).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            if (!IsDenied(pin) && !string.Equals(pin, previous, StringComparison.Ordinal))
            {
                return pin;
            }
        }
    }

    /// <summary>Whether <paramref name="pin"/> is on the deny list: all digits equal, or an ascending or descending run of digits (<c>0000</c>, <c>1111</c>, <c>1234</c>, <c>9876</c>).</summary>
    public static bool IsDenied(string pin)
    {
        var allSame = true;
        var ascending = true;
        var descending = true;
        for (var i = 1; i < pin.Length; i++)
        {
            allSame &= pin[i] == pin[i - 1];
            ascending &= pin[i] == pin[i - 1] + 1;
            descending &= pin[i] == pin[i - 1] - 1;
        }

        return allSame || ascending || descending;
    }
}
