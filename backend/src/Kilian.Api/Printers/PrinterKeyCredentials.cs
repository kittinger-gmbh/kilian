namespace Kilian.Api.Printers;

/// <summary>
/// One entry of the connector registration's <c>keyCredentials</c> in Microsoft Graph (research R3). Strings are the JSON values Graph expects:
/// <c>key</c> and <c>customKeyIdentifier</c> base64, dates ISO 8601 in UTC.
/// </summary>
public sealed record KeyCredential(
    string DisplayName,
    string Type,
    string Usage,
    string CustomKeyIdentifier,
    string Key,
    string StartDateTime,
    string EndDateTime);

/// <summary>Builds the desired <c>keyCredentials</c> list from the printers with a certificate (research R3, FR-023).</summary>
public static class PrinterKeyCredentials
{
    /// <summary>One entry per printer with a certificate, in printer id order; empty input gives an empty list (removes all).</summary>
    public static IReadOnlyList<KeyCredential> Build(
        IEnumerable<(Guid PrinterId, byte[] Der, DateTimeOffset NotBefore, DateTimeOffset NotAfter, string Thumbprint)> printers) =>
        printers
            .OrderBy(printer => printer.PrinterId)
            .Select(printer => new KeyCredential(
                $"kilian-printer-{printer.PrinterId:D}",
                "AsymmetricX509Cert",
                "Verify",
                Convert.ToBase64String(Convert.FromHexString(printer.Thumbprint)),
                Convert.ToBase64String(printer.Der),
                Iso(printer.NotBefore),
                Iso(printer.NotAfter)))
            .ToList();

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
}
