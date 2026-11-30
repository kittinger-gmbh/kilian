using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Kilian.Api.Printers;
using Kilian.TestSupport;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>The printer assertion check (research R2, T007): every failure returns a reason code and never throws.</summary>
public sealed class PrinterAssertionTests : IDisposable
{
    private static readonly Uri Audience = new("https://kilian.test/api/printer-connector");
    // Taken from the real clock once per class: the test certificates (TestCertificates) are valid from the day they are created.
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private readonly Guid _printerId = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private readonly X509Certificate2 _certificate;
    private readonly Printer _printer;

    public PrinterAssertionTests()
    {
        _certificate = TestCertificates.Create(_printerId, TimeSpan.FromDays(730), now: Now);
        _printer = PrinterFor(_printerId, _certificate);
    }

    public void Dispose() => _certificate.Dispose();

    private static Printer PrinterFor(Guid id, X509Certificate2? certificate) => new()
    {
        Id = id,
        Name = "Etiketten",
        CertificateDer = certificate is null ? null : TestCertificates.Der(certificate),
        CertificateThumbprint = certificate is null ? null : TestCertificates.ThumbprintSha1(certificate),
        CertificateNotAfter = certificate is null ? null : new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
    };

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private string Token(
        X509Certificate2? signer = null,
        string alg = "RS256",
        string? x5t = null,
        string? sub = null,
        string? aud = null,
        long? iat = null,
        long? exp = null)
    {
        signer ??= _certificate;
        var issued = iat ?? Now.ToUnixTimeSeconds();
        var header = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["alg"] = alg,
            ["typ"] = "JWT",
            ["x5t"] = x5t ?? Base64Url(SHA1.HashData(signer.RawData)),
        });
        var payload = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["sub"] = sub ?? _printerId.ToString("D"),
            ["aud"] = aud ?? Audience.ToString(),
            ["iat"] = issued,
            ["exp"] = exp ?? issued + 120,
        });
        var signingInput = $"{Base64Url(Encoding.UTF8.GetBytes(header))}.{Base64Url(Encoding.UTF8.GetBytes(payload))}";
        if (alg == "none")
        {
            return signingInput + ".";
        }

        using var rsa = signer.GetRSAPrivateKey()!;
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64Url(signature)}";
    }

    private PrinterAssertionResult Validate(string token, Printer? printer = null, DateTimeOffset? now = null) =>
        PrinterAssertion.Validate(token, printer ?? _printer, Audience, now ?? Now);

    [Fact]
    public void A_valid_assertion_is_accepted()
    {
        var result = Validate(Token());

        Assert.True(result.Ok);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void An_assertion_with_the_thumbprint_of_another_certificate_is_refused()
    {
        using var other = TestCertificates.Create(_printerId, now: Now);

        var result = Validate(Token(x5t: Base64Url(SHA1.HashData(other.RawData))));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.WrongThumbprint, result.Reason);
    }

    [Fact]
    public void An_assertion_for_another_printer_is_refused()
    {
        var result = Validate(Token(sub: Guid.NewGuid().ToString("D")));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.WrongSubject, result.Reason);
    }

    [Fact]
    public void An_expired_assertion_is_refused()
    {
        var result = Validate(Token(iat: Now.ToUnixTimeSeconds() - 600, exp: Now.ToUnixTimeSeconds() - 400));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.Expired, result.Reason);
    }

    [Fact]
    public void An_assertion_that_lives_longer_than_120_seconds_is_refused()
    {
        var iat = Now.ToUnixTimeSeconds();

        var result = Validate(Token(iat: iat, exp: iat + 121));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.LifetimeTooLong, result.Reason);
    }

    [Fact]
    public void An_assertion_issued_more_than_60_seconds_in_the_future_is_refused()
    {
        var iat = Now.ToUnixTimeSeconds() + 61;

        var result = Validate(Token(iat: iat, exp: iat + 120));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.IssuedInFuture, result.Reason);
    }

    [Fact]
    public void An_assertion_issued_within_the_clock_skew_is_accepted()
    {
        var iat = Now.ToUnixTimeSeconds() + 30;

        var result = Validate(Token(iat: iat, exp: iat + 120));

        Assert.True(result.Ok, result.Reason);
    }

    [Fact]
    public void An_assertion_for_another_audience_is_refused()
    {
        var result = Validate(Token(aud: "https://kilian.test/api/label-connector"));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.WrongAudience, result.Reason);
    }

    [Fact]
    public void A_signature_by_another_key_with_the_right_thumbprint_is_refused()
    {
        using var other = TestCertificates.Create(_printerId, now: Now);

        var result = Validate(Token(signer: other, x5t: Base64Url(SHA1.HashData(_certificate.RawData))));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.BadSignature, result.Reason);
    }

    [Theory]
    [InlineData("HS256")]
    [InlineData("RS384")]
    [InlineData("none")]
    public void An_algorithm_other_than_RS256_is_refused(string alg)
    {
        var result = Validate(Token(alg: alg));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.WrongAlgorithm, result.Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a token")]
    [InlineData("a.b.c")]
    [InlineData("a.b")]
    public void A_malformed_token_is_refused_without_throwing(string token)
    {
        var result = Validate(token);

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.Malformed, result.Reason);
    }

    [Fact]
    public void A_printer_without_a_certificate_refuses_every_assertion()
    {
        var result = Validate(Token(), PrinterFor(_printerId, certificate: null));

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.NoCertificate, result.Reason);
    }

    [Fact]
    public void A_certificate_outside_its_validity_is_refused()
    {
        var later = new DateTimeOffset(_certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero).AddDays(1);

        var result = Validate(Token(iat: later.ToUnixTimeSeconds()), now: later);

        Assert.False(result.Ok);
        Assert.Equal(PrinterAssertionReasons.CertificateNotValid, result.Reason);
    }

    [Fact]
    public void The_printer_id_can_be_read_from_the_token_without_verifying_it()
    {
        Assert.True(PrinterAssertion.TryReadPrinterId(Token(), out var id));
        Assert.Equal(_printerId, id);

        Assert.False(PrinterAssertion.TryReadPrinterId("garbage", out _));
        Assert.False(PrinterAssertion.TryReadPrinterId(Token(sub: "not-a-guid"), out _));
    }
}
