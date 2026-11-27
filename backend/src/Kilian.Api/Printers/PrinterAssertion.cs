using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.Printers;

/// <summary>The reason codes of a refused printer assertion. Logged and counted, never sent to the caller in detail.</summary>
public static class PrinterAssertionReasons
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

/// <summary>Outcome of <see cref="PrinterAssertion.Validate"/>.</summary>
public readonly record struct PrinterAssertionResult(bool Ok, string? Reason);

/// <summary>Validates the <c>Kilian-Printer-Assertion</c> header (research R2).</summary>
public static class PrinterAssertion
{
    /// <summary>Clock skew allowed for <c>iat</c> and <c>exp</c>.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(60);

    /// <summary>The longest allowed time between <c>iat</c> and <c>exp</c>.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromSeconds(120);

    /// <summary>Reads <c>sub</c> as a GUID without verifying anything, to find the printer whose certificate verifies the token.</summary>
    public static bool TryReadPrinterId(string jws, out Guid printerId)
    {
        printerId = Guid.Empty;
        try
        {
            return Guid.TryParse(new JsonWebToken(jws).Subject, out printerId);
        }
        catch (Exception exception) when (exception is ArgumentException or SecurityTokenException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Checks the token against the printer's stored certificate. Never throws.</summary>
    public static PrinterAssertionResult Validate(string jws, Printer printer, Uri audience, DateTimeOffset now)
    {
        try
        {
            return ValidateCore(jws, printer, audience, now);
        }
        catch (Exception exception) when (exception is ArgumentException or SecurityTokenException or FormatException or CryptographicException or InvalidOperationException or OverflowException)
        {
            return Refuse(PrinterAssertionReasons.Malformed);
        }
    }

    private static PrinterAssertionResult ValidateCore(string jws, Printer printer, Uri audience, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(jws))
        {
            return Refuse(PrinterAssertionReasons.Malformed);
        }

        var token = new JsonWebToken(jws);
        if (!string.Equals(token.Alg, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
        {
            return Refuse(PrinterAssertionReasons.WrongAlgorithm);
        }

        if (printer.CertificateDer is not { Length: > 0 } der || string.IsNullOrEmpty(printer.CertificateThumbprint))
        {
            return Refuse(PrinterAssertionReasons.NoCertificate);
        }

        var expectedX5t = Base64UrlEncoder.Encode(Convert.FromHexString(printer.CertificateThumbprint));
        if (!string.Equals(token.X5t, expectedX5t, StringComparison.Ordinal))
        {
            return Refuse(PrinterAssertionReasons.WrongThumbprint);
        }

        if (!Guid.TryParse(token.Subject, out var subject) || subject != printer.Id)
        {
            return Refuse(PrinterAssertionReasons.WrongSubject);
        }

        if (!token.Audiences.Contains(audience.ToString()) && !token.Audiences.Contains(audience.AbsoluteUri.TrimEnd('/')))
        {
            return Refuse(PrinterAssertionReasons.WrongAudience);
        }

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(token.GetPayloadValue<long>("iat"));
        var expires = DateTimeOffset.FromUnixTimeSeconds(token.GetPayloadValue<long>("exp"));
        if (issuedAt > now + ClockSkew)
        {
            return Refuse(PrinterAssertionReasons.IssuedInFuture);
        }

        if (expires < now - ClockSkew)
        {
            return Refuse(PrinterAssertionReasons.Expired);
        }

        if (expires - issuedAt > MaxLifetime)
        {
            return Refuse(PrinterAssertionReasons.LifetimeTooLong);
        }

        using var certificate = X509CertificateLoader.LoadCertificate(der);
        if (now < new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero)
            || now > new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero))
        {
            return Refuse(PrinterAssertionReasons.CertificateNotValid);
        }

        var key = new X509SecurityKey(certificate);
        var provider = key.CryptoProviderFactory.CreateForVerifying(key, SecurityAlgorithms.RsaSha256);
        try
        {
            var signedBytes = Encoding.UTF8.GetBytes($"{token.EncodedHeader}.{token.EncodedPayload}");
            return provider.Verify(signedBytes, Base64UrlEncoder.DecodeBytes(token.EncodedSignature))
                ? new PrinterAssertionResult(true, null)
                : Refuse(PrinterAssertionReasons.BadSignature);
        }
        finally
        {
            key.CryptoProviderFactory.ReleaseSignatureProvider(provider);
        }
    }

    private static PrinterAssertionResult Refuse(string reason) => new(false, reason);
}
