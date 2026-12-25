using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Kilian.Api.Printers;

/// <summary>The codes of a refused certificate upload (research R10).</summary>
public static class PrinterCertificateErrors
{
    public const string Invalid = "certificateInvalid";
    public const string Expired = "certificateExpired";
    public const string WrongPrinter = "certificateWrongPrinter";

    public const string TooLong = "certificateTooLong";
    public const string InUse = "certificateInUse";
}

/// <summary>The result of <see cref="PrinterCertificate.Parse"/>: either an error code or the data to store.</summary>
public sealed record PrinterCertificateParse(string? Error, byte[]? Der, string? Thumbprint, DateTimeOffset NotBefore, DateTimeOffset NotAfter)
{
    /// <summary>Whether the certificate may be stored.</summary>
    public bool Ok => Error is null;
}

/// <summary>Parses and checks an uploaded printer certificate (research R10).</summary>
public static class PrinterCertificate
{
    /// <summary>The largest accepted file.</summary>
    public const int MaxFileBytes = 16 * 1024;

    private const int MinimumKeyBits = 2048;
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaximumValidity = TimeSpan.FromDays(3 * 366);

    /// <summary>
    /// Checks <paramref name="file"/> (DER, PEM, or bare Base64 of a DER certificate as written by connector 1.0.0 and 1.0.1;
    /// public part only). Never throws.
    /// </summary>
    public static PrinterCertificateParse Parse(byte[] file, Guid printerId, DateTimeOffset now) =>
        Parse(file, $"kilian-printer-{printerId:D}", PrinterCertificateErrors.WrongPrinter, now);

    private static PrinterCertificateParse Parse(byte[] file, string expectedName, string wrongSubjectError, DateTimeOffset now)
    {
        if (file.Length == 0 || file.Length > MaxFileBytes)
        {
            return Fail(PrinterCertificateErrors.Invalid);
        }

        try
        {
            var der = ToDer(file);
            if (der is null)
            {
                return Fail(PrinterCertificateErrors.Invalid);
            }

            using var certificate = X509CertificateLoader.LoadCertificate(der);
            if (certificate.HasPrivateKey)
            {
                return Fail(PrinterCertificateErrors.Invalid);
            }

            using var rsa = certificate.GetRSAPublicKey();
            if (rsa is null || rsa.KeySize < MinimumKeyBits)
            {
                return Fail(PrinterCertificateErrors.Invalid);
            }

            var notBefore = new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
            var notAfter = new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            if (notAfter <= now || notBefore > now + FutureTolerance)
            {
                return Fail(PrinterCertificateErrors.Expired);
            }

            if (!string.Equals(certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false), expectedName, StringComparison.OrdinalIgnoreCase))
            {
                return Fail(wrongSubjectError);
            }

            if (notAfter - notBefore > MaximumValidity)
            {
                return Fail(PrinterCertificateErrors.TooLong);
            }

            return new PrinterCertificateParse(null, certificate.RawData, Convert.ToHexString(SHA1.HashData(certificate.RawData)), notBefore, notAfter);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return Fail(PrinterCertificateErrors.Invalid);
        }
    }

    /// <summary>
    /// The DER bytes of a DER, PEM or bare Base64 file; <c>null</c> when a PEM file holds a private key or no certificate, or
    /// when the text is neither PEM nor Base64 of a DER certificate.
    /// </summary>
    private static byte[]? ToDer(byte[] file)
    {
        // PEM is ASCII text with a "-----BEGIN" line; DER starts with the ASN.1 sequence tag 0x30.
        if (file[0] == 0x30)
        {
            return file;
        }

        var text = Encoding.ASCII.GetString(file);
        if (text.Contains("PRIVATE KEY", StringComparison.Ordinal))
        {
            return null;
        }

        if (PemEncoding.TryFind(text, out var pem))
        {
            return text.AsSpan(pem.Label).SequenceEqual("CERTIFICATE")
                ? Convert.FromBase64String(text.AsSpan(pem.Base64Data).ToString())
                : null;
        }

        // Bare Base64 of a DER certificate (one line, as connector 1.0.0 and 1.0.1 wrote it). Accepted only when the decoded
        // bytes start with the sequence tag; the X509 checks in Parse then decide whether it is a certificate.
        var buffer = new byte[file.Length];
        if (!Convert.TryFromBase64String(text.Trim(), buffer, out var written) || written == 0 || buffer[0] != 0x30)
        {
            return null;
        }

        return buffer[..written];
    }

    private static PrinterCertificateParse Fail(string error) => new(error, null, null, default, default);
}
