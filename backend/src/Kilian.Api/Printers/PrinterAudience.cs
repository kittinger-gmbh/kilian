namespace Kilian.Api.Printers;

/// <summary>Whether the connector guard may take the audience from the request's own scheme and host (test auth only).</summary>
/// <param name="AllowRequestHost"><c>true</c> only with the E2E test-auth switch; production never falls back to the request host.</param>
public sealed record PrinterAudienceSettings(bool AllowRequestHost);

/// <summary>The audience of the printer assertion (contracts/connector.md): the configured public base URL plus <c>/api/printer-connector</c>.</summary>
public static class PrinterAudience
{
    /// <summary>Resolves the audience, or <c>null</c> when none may be used (fail closed).</summary>
    /// <param name="publicBaseUrl"><c>Printers:PublicBaseUrl</c>; only its scheme and authority are used.</param>
    /// <param name="allowRequestHost">Whether an empty base URL may fall back to <paramref name="requestRoot"/> (test auth only).</param>
    /// <param name="requestRoot">The request's <c>scheme://host</c>.</param>
    public static Uri? Resolve(string? publicBaseUrl, bool allowRequestHost, string requestRoot)
    {
        if (!string.IsNullOrWhiteSpace(publicBaseUrl))
        {
            return Uri.TryCreate(publicBaseUrl.Trim(), UriKind.Absolute, out var configured)
                ? new Uri(configured.GetLeftPart(UriPartial.Authority) + PrinterConnectorAuth.RoutePrefix)
                : null;
        }

        return allowRequestHost ? new Uri(requestRoot + PrinterConnectorAuth.RoutePrefix) : null;
    }
}
