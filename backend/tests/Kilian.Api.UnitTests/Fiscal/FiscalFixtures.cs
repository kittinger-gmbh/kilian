using System.Globalization;
using System.Text.Json;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>
/// Reads the fiskaltrust fixtures (<c>backend/tests/Fixtures/fiskaltrust</c>, feature 012; recorded in spike S1 except the cases its README lists as
/// provisional) and compares JSON by value: property order and the spelling of numbers (<c>2</c> and <c>2.0</c>) do not matter. The recorded requests
/// carry random receipt references and the moment of the run, so those properties are compared by presence only.
/// </summary>
internal static class FiscalFixtures
{
    public const string CashBoxPlaceholder = "00000000-0000-0000-0000-000000000000";

    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "fiskaltrust", name));

    public static string Request(string fiscalCase) => Read($"{fiscalCase}.request.json");

    public static string Response(string fiscalCase) => Read($"{fiscalCase}.response.json");

    private static readonly HashSet<string> RunSpecific = ["cbReceiptReference", "cbReceiptMoment", "cbPreviousReceiptReference"];

    /// <summary>
    /// Asserts that the two JSON texts are equal by value, ignoring <c>ftCashBoxID</c> (the connector inserts it). The receipt references and the
    /// receipt moment of a recorded request differ from run to run, so only their presence is compared.
    /// </summary>
    public static void AssertJsonEqual(string expected, string actual)
    {
        using var expectedJson = JsonDocument.Parse(expected);
        using var actualJson = JsonDocument.Parse(actual);
        Assert.Equal(Canonical(expectedJson.RootElement, true, true), Canonical(actualJson.RootElement, true, true));
    }

    /// <summary>A canonical text: sorted properties, numbers as decimals; the cashbox property is dropped at the top level when asked.</summary>
    public static string Canonical(JsonElement element, bool dropCashBox = false, bool maskRunSpecific = false) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => "{" + string.Join(",",
                element.EnumerateObject()
                    .Where(p => !(dropCashBox && p.Name == "ftCashBoxID"))
                    .OrderBy(p => p.Name, StringComparer.Ordinal)
                    .Select(p => $"\"{p.Name}\":{(maskRunSpecific && dropCashBox && RunSpecific.Contains(p.Name) ? "\"*\"" : Canonical(p.Value))}")) + "}",
            JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(e => Canonical(e))) + "]",
            JsonValueKind.Number => element.TryGetDecimal(out var number)
                ? number.ToString("0.########", CultureInfo.InvariantCulture)
                : element.GetRawText(),
            JsonValueKind.String => JsonSerializer.Serialize(element.GetString()),
            _ => element.GetRawText(),
        };
}
