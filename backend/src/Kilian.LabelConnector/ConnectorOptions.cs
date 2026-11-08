using Microsoft.Extensions.Options;

namespace Kilian.LabelConnector;

/// <summary>Section <c>Connector</c> of <c>appsettings.json</c> (contracts/connector.md, "Configuration").</summary>
public sealed class ConnectorOptions
{
    public const string SectionName = "Connector";

    public string KilianBaseUrl { get; set; } = "";

    public string TenantId { get; set; } = "";

    /// <summary>The client id of <c>kilian-label-connector-prod</c>, from the identity deployment.</summary>
    public string ClientId { get; set; } = "";

    public string KilianScope { get; set; } = "";

    public string CertificateThumbprint { get; set; } = "";

    public string PrinterName { get; set; } = "";
}

/// <summary>
/// Rejects missing, placeholder or invalid values. Each failure names the configuration key, so the service stops at start
/// with an Event Log error that says which key to fix.
/// </summary>
public sealed class ConnectorOptionsValidator : IValidateOptions<ConnectorOptions>
{
    public ValidateOptionsResult Validate(string? name, ConnectorOptions options)
    {
        var failures = new List<string>();

        if (!Uri.TryCreate(options.KilianBaseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add("Connector:KilianBaseUrl must be an absolute https URL.");
        }

        if (!IsSet(options.TenantId) || !Guid.TryParse(options.TenantId, out _))
        {
            failures.Add("Connector:TenantId must be a GUID.");
        }

        if (!IsSet(options.ClientId) || !Guid.TryParse(options.ClientId, out _))
        {
            failures.Add("Connector:ClientId must be a GUID.");
        }

        if (!IsSet(options.KilianScope))
        {
            failures.Add("Connector:KilianScope must be set, for example api://<kilian client id>/.default.");
        }

        if (!IsSet(options.CertificateThumbprint) || options.CertificateThumbprint.Length != 40 || !options.CertificateThumbprint.All(Uri.IsHexDigit))
        {
            failures.Add("Connector:CertificateThumbprint must be the 40-character thumbprint of a certificate in LocalMachine\\My.");
        }

        if (!IsSet(options.PrinterName))
        {
            failures.Add("Connector:PrinterName must name the print queue.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>A value is set when it is not empty and not one of the <c>&lt;…&gt;</c> placeholders shipped in appsettings.json.</summary>
    private static bool IsSet(string value) => !string.IsNullOrWhiteSpace(value) && !value.Contains('<') && !value.Contains('>');
}

/// <summary>Validates section <c>Printer</c>, the printer profile (contracts/connector.md, "Configuration").</summary>
public sealed class PrinterProfileValidator : IValidateOptions<PrinterProfile>
{
    public ValidateOptionsResult Validate(string? name, PrinterProfile profile)
    {
        var failures = new List<string>();

        if (profile.Model != "LW450")
        {
            failures.Add("Printer:Model must be LW450, the only supported printer model.");
        }

        if (profile.Dpi != 300)
        {
            failures.Add("Printer:Dpi must be 300.");
        }

        if (profile.DotTab < 0)
        {
            failures.Add("Printer:DotTab must not be negative.");
        }

        if (profile.TopOffsetLines < 0)
        {
            failures.Add("Printer:TopOffsetLines must not be negative.");
        }

        if (profile.LabelLines <= 0)
        {
            failures.Add("Printer:LabelLines must be positive.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
