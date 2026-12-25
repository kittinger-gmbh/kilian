using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.Printers;

/// <summary>The reason codes of a refused device assertion. Logged and counted, never sent to the caller in detail.</summary>
public static class DeviceAssertionReasons
{
    public const string Malformed = "malformed";
    public const string WrongAlgorithm = "wrongAlgorithm";
    public const string NoCertificate = "noCertificate";
    public const string CertificateNotValid = "certificateNotValid";
    public const string WrongThumbprint = "wrongThumbprint";
    public const string WrongSubject = "wrongSubject";
    public const string WrongAudience = "wrongAudience";
    public const string Expired = "expired";
    public const string LifetimeTooLong = "lifetimeTooLong";
    public const string IssuedInFuture = "issuedInFuture";
    public const string BadSignature = "badSignature";
}

/// <summary>What the validator needs to know about the device a token names. A printer maps onto it.</summary>
public sealed record DeviceCertificate(Guid Id, byte[]? CertificateDer, string? CertificateThumbprint);

/// <summary>Outcome of <see cref="DeviceAssertion.Validate(string, Uri, Func{Guid, DeviceCertificate?}, DateTimeOffset)"/>.</summary>
public readonly record struct DeviceAssertionResult(bool Ok, string? Reason);

/// <summary>
/// Validates a device assertion (feature 011 research R2): the JWS a connector installation sends in
/// <c>Kilian-Printer-Assertion</c>. The expected audience and the certificate lookup are parameters.
/// </summary>
public static class DeviceAssertion
{
    /// <summary>Clock skew allowed for <c>iat</c> and <c>exp</c>.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(60);

    /// <summary>The longest allowed time between <c>iat</c> and <c>exp</c>.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromSeconds(120);

    /// <summary>Reads <c>sub</c> as a GUID without verifying anything, to find the device whose certificate verifies the token.</summary>
    public static bool TryReadDeviceId(string jws, out Guid deviceId)
    {
        deviceId = Guid.Empty;
        try
        {
            return Guid.TryParse(new JsonWebToken(jws).Subject, out deviceId);
        }
        catch (Exception exception) when (exception is ArgumentException or SecurityTokenException or FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads <c>sub</c>, asks <paramref name="lookup"/> for that device (<c>null</c> = unknown, reason <c>noCertificate</c>) and checks the token
    /// against its certificate. Never throws.
    /// </summary>
    public static DeviceAssertionResult Validate(string jws, Uri audience, Func<Guid, DeviceCertificate?> lookup, DateTimeOffset now)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(jws))
            {
                return Refuse(DeviceAssertionReasons.Malformed);
            }

            var token = new JsonWebToken(jws);
            if (!string.Equals(token.Alg, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
            {
                return Refuse(DeviceAssertionReasons.WrongAlgorithm);
            }

            if (!Guid.TryParse(token.Subject, out var deviceId))
            {
                return Refuse(DeviceAssertionReasons.Malformed);
            }

            return lookup(deviceId) is { } device
                ? Check(token, device, audience, now)
                : Refuse(DeviceAssertionReasons.NoCertificate);
        }
        catch (Exception exception) when (IsMalformed(exception))
        {
            return Refuse(DeviceAssertionReasons.Malformed);
        }
    }

    /// <summary>Checks a token against a known device. Never throws.</summary>
    internal static DeviceAssertionResult Validate(string jws, DeviceCertificate device, Uri audience, DateTimeOffset now)
    {
        try
        {
            return string.IsNullOrWhiteSpace(jws)
                ? Refuse(DeviceAssertionReasons.Malformed)
                : Check(new JsonWebToken(jws), device, audience, now);
        }
        catch (Exception exception) when (IsMalformed(exception))
        {
            return Refuse(DeviceAssertionReasons.Malformed);
        }
    }

    private static bool IsMalformed(Exception exception) =>
        exception is ArgumentException or SecurityTokenException or FormatException or CryptographicException or InvalidOperationException or OverflowException;

    private static DeviceAssertionResult Check(JsonWebToken token, DeviceCertificate device, Uri audience, DateTimeOffset now)
    {
        if (!string.Equals(token.Alg, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
        {
            return Refuse(DeviceAssertionReasons.WrongAlgorithm);
        }

        if (device.CertificateDer is not { Length: > 0 } der || string.IsNullOrEmpty(device.CertificateThumbprint))
        {
            return Refuse(DeviceAssertionReasons.NoCertificate);
        }

        var expectedX5t = Base64UrlEncoder.Encode(Convert.FromHexString(device.CertificateThumbprint));
        if (!string.Equals(token.X5t, expectedX5t, StringComparison.Ordinal))
        {
            return Refuse(DeviceAssertionReasons.WrongThumbprint);
        }

        if (!Guid.TryParse(token.Subject, out var subject) || subject != device.Id)
        {
            return Refuse(DeviceAssertionReasons.WrongSubject);
        }

        if (!token.Audiences.Contains(audience.ToString()) && !token.Audiences.Contains(audience.AbsoluteUri.TrimEnd('/')))
        {
            return Refuse(DeviceAssertionReasons.WrongAudience);
        }

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(token.GetPayloadValue<long>("iat"));
        var expires = DateTimeOffset.FromUnixTimeSeconds(token.GetPayloadValue<long>("exp"));
        if (issuedAt > now + ClockSkew)
        {
            return Refuse(DeviceAssertionReasons.IssuedInFuture);
        }

        if (expires < now - ClockSkew)
        {
            return Refuse(DeviceAssertionReasons.Expired);
        }

        if (expires - issuedAt > MaxLifetime)
        {
            return Refuse(DeviceAssertionReasons.LifetimeTooLong);
        }

        using var certificate = X509CertificateLoader.LoadCertificate(der);
        if (now < new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero)
            || now > new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero))
        {
            return Refuse(DeviceAssertionReasons.CertificateNotValid);
        }

        var key = new X509SecurityKey(certificate);
        var provider = key.CryptoProviderFactory.CreateForVerifying(key, SecurityAlgorithms.RsaSha256);
        try
        {
            var signedBytes = Encoding.UTF8.GetBytes($"{token.EncodedHeader}.{token.EncodedPayload}");
            return provider.Verify(signedBytes, Base64UrlEncoder.DecodeBytes(token.EncodedSignature))
                ? new DeviceAssertionResult(true, null)
                : Refuse(DeviceAssertionReasons.BadSignature);
        }
        finally
        {
            key.CryptoProviderFactory.ReleaseSignatureProvider(provider);
        }
    }

    private static DeviceAssertionResult Refuse(string reason) => new(false, reason);
}

/// <summary>The audience of a device assertion: the configured public base URL plus the route prefix of the connector endpoints.</summary>
public static class DeviceAudience
{
    public const string PrinterConnectorPath = "/api/printer-connector";

    /// <summary>Resolves the audience, or <c>null</c> when none may be used (fail closed).</summary>
    /// <param name="publicBaseUrl">The configured public base URL; only its scheme and authority are used.</param>
    /// <param name="allowRequestHost">Whether an empty base URL may fall back to <paramref name="requestRoot"/> (test auth only).</param>
    /// <param name="requestRoot">The request's <c>scheme://host</c>.</param>
    /// <param name="routePrefix"><see cref="PrinterConnectorPath"/>.</param>
    public static Uri? Resolve(string? publicBaseUrl, bool allowRequestHost, string requestRoot, string routePrefix)
    {
        if (!string.IsNullOrWhiteSpace(publicBaseUrl))
        {
            return Uri.TryCreate(publicBaseUrl.Trim(), UriKind.Absolute, out var configured)
                ? new Uri(configured.GetLeftPart(UriPartial.Authority) + routePrefix)
                : null;
        }

        return allowRequestHost ? new Uri(requestRoot + routePrefix) : null;
    }
}
