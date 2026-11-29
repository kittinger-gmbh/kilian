using System.Security.Cryptography;

namespace Kilian.Api.CardTerminals;

/// <summary>The 4-digit menu PIN of a card terminal (research R3).</summary>
public static class MenuPin
{
    /// <summary>Draws a 4-digit PIN that is not on the deny list and not the previous PIN.</summary>
    public static string Generate(string? previous, RandomNumberGenerator rng) => throw new NotImplementedException();
}
