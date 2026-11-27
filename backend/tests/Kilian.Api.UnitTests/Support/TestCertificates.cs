using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Kilian.TestSupport;

/// <summary>
/// Creates printer test certificates in memory (RSA, self-signed). Shared with the integration and connector test
/// projects through <c>&lt;Compile Include&gt;</c>. Nothing is written to disk and no key is ever committed.
/// </summary>
public static class TestCertificates
{
    /// <summary>
    /// Creates a self-signed RSA certificate with its private key for a printer. The subject defaults to
    /// <c>CN=kilian-printer-&lt;printerId&gt;</c>, the naming used by the credential store (lower-case <c>D</c> format).
    /// </summary>
    /// <param name="printerId">Printer the certificate belongs to.</param>
    /// <param name="validity">Validity from now; defaults to two years.</param>
    /// <param name="keySize">RSA key size; defaults to 2048.</param>
    /// <param name="subject">Overrides the subject, e.g. to test a certificate of another printer.</param>
    public static X509Certificate2 Create(Guid printerId, TimeSpan? validity = null, int keySize = 2048, string? subject = null)
    {
        using var rsa = RSA.Create(keySize);
        var request = new CertificateRequest(
            subject ?? $"CN=kilian-printer-{printerId:D}",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var now = DateTimeOffset.UtcNow;
        using var created = request.CreateSelfSigned(now.AddDays(-1), now.Add(validity ?? TimeSpan.FromDays(730)));

        // Re-import with the private key so the certificate can sign, and is exportable for tests that need PFX data.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), password: null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>The DER encoding of the certificate (public part only).</summary>
    public static byte[] Der(X509Certificate2 certificate) => certificate.RawData;

    /// <summary>The PEM encoding of the certificate (public part only), as the printer's certificate upload accepts it.</summary>
    public static string Pem(X509Certificate2 certificate) =>
        PemEncoding.WriteString("CERTIFICATE", certificate.RawData);

    /// <summary>
    /// The SHA-1 thumbprint as stored in <c>Printers.CertificateThumbprint</c>: 40 upper-case hex characters.
    /// The <c>x5t</c> header of a printer assertion is the base64url encoding of the same 20 bytes.
    /// </summary>
    public static string ThumbprintSha1(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA1.HashData(certificate.RawData));
}
