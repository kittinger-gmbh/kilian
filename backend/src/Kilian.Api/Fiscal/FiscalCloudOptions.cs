namespace Kilian.Api.Fiscal;

/// <summary>
/// The fiskaltrust cloud cashbox settings (feature 012, research R26, spec FR-008). The cashbox id and the access token are Key Vault
/// secrets handed in through Container Apps secret references; they are never stored in the database, returned by the API, shown,
/// logged or exported. <see cref="ToString"/> is redacted so that a logged options object cannot leak them.
/// </summary>
public sealed class FiscalCloudOptions
{
    public const string SectionName = "Fiscal";

    /// <summary>Signing through the cloud cashbox is on. Off by default; while off, no call leaves the app.</summary>
    public bool Enabled { get; set; }

    /// <summary>The PosSystem API v2 base URL, for example <c>https://possystem-api-sandbox.fiskaltrust.eu/v2</c>.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>The fiskaltrust POS system id (<c>x-possystem-id</c>). A plain setting, not a secret.</summary>
    public string? PosSystemId { get; set; }

    /// <summary>The cashbox id (<c>x-cashbox-id</c>). A Key Vault secret.</summary>
    public string? CashBoxId { get; set; }

    /// <summary>The cashbox access token (<c>x-cashbox-accesstoken</c>). A Key Vault secret.</summary>
    public string? AccessToken { get; set; }

    /// <summary>True when signing is on and every required value is present; otherwise the status is "Nicht eingerichtet" and nothing is sent.</summary>
    public bool IsConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(BaseUrl)
        && !string.IsNullOrWhiteSpace(PosSystemId)
        && !string.IsNullOrWhiteSpace(CashBoxId)
        && !string.IsNullOrWhiteSpace(AccessToken);

    /// <summary>
    /// The base URL must be https and under fiskaltrust.eu or fiskaltrust.at (R26). A missing value is not checked here: it leaves
    /// signing refused as "Nicht eingerichtet" (FR-008), so the app still starts.
    /// </summary>
    public static bool IsAllowedBaseUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.EndsWith(".fiskaltrust.eu", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".fiskaltrust.at", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("fiskaltrust.eu", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("fiskaltrust.at", StringComparison.OrdinalIgnoreCase));

    public override string ToString() => $"{nameof(FiscalCloudOptions)} (Enabled: {Enabled}, values redacted)";
}
