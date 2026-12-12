using System.Globalization;
using System.Text.RegularExpressions;

namespace Kilian.Api.Customers;

/// <summary>
/// Duplicate warning keys (research R10, FR-008). Both keys are compared in memory after loading the customers with the same PLZ; no key is
/// stored, so changing this function needs no data migration. Names and streets fold <c>ß</c> to <c>ss</c>; a street suffix
/// <c>strasse</c>, <c>straße</c> or <c>str.</c> becomes <c>str</c>. House number, PLZ and Ort only ignore case and spaces.
/// </summary>
public static class DuplicateKeys
{
    /// <summary>The name key <c>first|last|plz|ort</c>.</summary>
    public static string NameKey(string firstName, string lastName, string plz, string place) =>
        string.Join('|', FoldName(firstName), FoldName(lastName), Fold(plz), Fold(place));

    /// <summary>The address key <c>street|houseNumber|plz|ort</c>, or <c>null</c> without a street (no address match is possible).</summary>
    public static string? AddressKey(string street, string houseNumber, string plz, string place)
    {
        var streetKey = FoldStreet(street);
        return streetKey.Length == 0
            ? null
            : string.Join('|', streetKey, Fold(houseNumber), Fold(plz), Fold(place));
    }

    /// <summary>Lower-cased (invariant) and without whitespace.</summary>
    private static string Fold(string value) =>
        string.Concat(value.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)));

    private static string FoldName(string value) => Fold(value).Replace("ß", "ss", StringComparison.Ordinal);

    private static string FoldStreet(string value) =>
        Regex.Replace(FoldName(value), "(strasse|str\\.)(?=-|$)", "str", RegexOptions.CultureInvariant);
}
