using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Kilian.Api.Printers;
using Kilian.TestSupport;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>The certificate upload checks (research R10, T008).</summary>
public sealed class PrinterCertificateTests
{
    private static readonly Guid PrinterId = Guid.Parse("01930000-0000-7000-8000-000000000001");

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    [Fact]
    public void A_der_certificate_is_accepted_and_carries_der_thumbprint_and_expiry()
    {
        using var certificate = TestCertificates.Create(PrinterId);

        var result = PrinterCertificate.Parse(TestCertificates.Der(certificate), PrinterId, Now);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(TestCertificates.Der(certificate), result.Der);
        Assert.Equal(TestCertificates.ThumbprintSha1(certificate), result.Thumbprint);
        Assert.Equal(40, result.Thumbprint!.Length);
        Assert.Equal(result.Thumbprint.ToUpperInvariant(), result.Thumbprint);
        Assert.Equal(new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero), result.NotAfter);
    }

    [Fact]
    public void A_pem_certificate_is_accepted()
    {
        using var certificate = TestCertificates.Create(PrinterId);

        var result = PrinterCertificate.Parse(System.Text.Encoding.ASCII.GetBytes(TestCertificates.Pem(certificate)), PrinterId, Now);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(TestCertificates.Der(certificate), result.Der);
    }

    [Fact]
    public void A_pem_certificate_with_64_character_lines_is_accepted()
    {
        using var certificate = TestCertificates.Create(PrinterId, now: Now);
        var pem = TestCertificates.Pem(certificate);
        Assert.All(pem.Split('\n').Where(line => !line.StartsWith("-----", StringComparison.Ordinal)), line => Assert.True(line.Trim().Length <= 64));

        var result = PrinterCertificate.Parse(System.Text.Encoding.ASCII.GetBytes(pem), PrinterId, Now);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(TestCertificates.Der(certificate), result.Der);
    }

    [Fact]
    public void A_bare_base64_certificate_on_one_line_is_accepted()
    {
        using var certificate = TestCertificates.Create(PrinterId, now: Now);
        var file = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(TestCertificates.Der(certificate)));

        var result = PrinterCertificate.Parse(file, PrinterId, Now);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(TestCertificates.Der(certificate), result.Der);
        Assert.Equal(TestCertificates.ThumbprintSha1(certificate), result.Thumbprint);
    }

    [Fact]
    public void A_bare_base64_certificate_with_a_trailing_crlf_is_accepted()
    {
        using var certificate = TestCertificates.Create(PrinterId, now: Now);
        var file = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(TestCertificates.Der(certificate)) + "\r\n");

        var result = PrinterCertificate.Parse(file, PrinterId, Now);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(TestCertificates.Der(certificate), result.Der);
    }

    [Fact]
    public void Base64_of_garbage_is_invalid()
    {
        var file = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String("this is not a certificate"u8.ToArray()) + "\r\n");

        var result = PrinterCertificate.Parse(file, PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.Invalid, result.Error);
    }

    [Fact]
    public void A_file_larger_than_16_KB_is_invalid()
    {
        var result = PrinterCertificate.Parse(new byte[16 * 1024 + 1], PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.Invalid, result.Error);
    }

    [Fact]
    public void Garbage_is_invalid()
    {
        var result = PrinterCertificate.Parse("this is not a certificate"u8.ToArray(), PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.Invalid, result.Error);
    }

    [Fact]
    public void An_empty_file_is_invalid()
    {
        Assert.Equal(PrinterCertificateErrors.Invalid, PrinterCertificate.Parse([], PrinterId, Now).Error);
    }

    [Fact]
    public void An_rsa_key_of_1024_bits_is_invalid()
    {
        using var certificate = TestCertificates.Create(PrinterId, keySize: 1024);

        var result = PrinterCertificate.Parse(TestCertificates.Der(certificate), PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.Invalid, result.Error);
    }

    [Fact]
    public void An_ecdsa_certificate_is_invalid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=kilian-printer-{PrinterId:D}", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

        var result = PrinterCertificate.Parse(certificate.RawData, PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.Invalid, result.Error);
    }

    [Fact]
    public void A_file_with_a_private_key_is_invalid()
    {
        using var certificate = TestCertificates.Create(PrinterId);

        var pfx = certificate.Export(X509ContentType.Pfx);
        Assert.Equal(PrinterCertificateErrors.Invalid, PrinterCertificate.Parse(pfx, PrinterId, Now).Error);

        var pem = TestCertificates.Pem(certificate) + System.Security.Cryptography.PemEncoding.WriteString("PRIVATE KEY", certificate.GetRSAPrivateKey()!.ExportPkcs8PrivateKey());
        Assert.Equal(PrinterCertificateErrors.Invalid, PrinterCertificate.Parse(System.Text.Encoding.ASCII.GetBytes(pem), PrinterId, Now).Error);
    }

    [Fact]
    public void A_certificate_that_has_expired_is_refused()
    {
        using var certificate = TestCertificates.Create(PrinterId, TimeSpan.FromDays(30));

        var result = PrinterCertificate.Parse(TestCertificates.Der(certificate), PrinterId, Now.AddDays(60));

        Assert.Equal(PrinterCertificateErrors.Expired, result.Error);
    }

    [Fact]
    public void A_certificate_that_starts_more_than_five_minutes_in_the_future_is_refused()
    {
        using var certificate = TestCertificates.Create(PrinterId);

        // The helper starts the validity one day in the past, so pretend it is two days ago.
        var result = PrinterCertificate.Parse(TestCertificates.Der(certificate), PrinterId, Now.AddDays(-2));

        Assert.Equal(PrinterCertificateErrors.Expired, result.Error);
    }

    [Fact]
    public void A_certificate_of_another_printer_is_refused()
    {
        using var certificate = TestCertificates.Create(Guid.NewGuid());

        var result = PrinterCertificate.Parse(TestCertificates.Der(certificate), PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.WrongPrinter, result.Error);
    }

    [Fact]
    public void A_certificate_valid_for_more_than_three_years_is_refused()
    {
        using var certificate = TestCertificates.Create(PrinterId, TimeSpan.FromDays(4 * 365));

        var result = PrinterCertificate.Parse(TestCertificates.Der(certificate), PrinterId, Now);

        Assert.Equal(PrinterCertificateErrors.TooLong, result.Error);
    }
}
