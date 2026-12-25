using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Kilian.Api.Printers;
using Kilian.TestSupport;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>
/// The shared device assertion check (feature 011 research R2): <c>PrinterAssertion</c> is a thin wrapper around a validator that takes the expected audience and a certificate
/// lookup. Only printers use it since the fiscal middleware connection was removed (feature 012, T132); the tests keep a second device and a second audience to prove that
/// an assertion is bound to its audience and to the device whose certificate verifies it.
/// </summary>
public sealed class DeviceAssertionTests : IDisposable
{
    private static readonly Uri PrinterAudienceUri = new("https://kilian.test/api/printer-connector");
    private const string OtherConnectorPath = "/api/other-connector";
    private static readonly Uri OtherAudienceUri = new("https://kilian.test/api/other-connector");
    // The real time, whole seconds, as in PrinterAssertionTests: TestCertificates start their validity at the real time,
    // so a fixed date breaks as soon as it lies before the certificate's NotBefore.
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private readonly Guid _otherId = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private readonly Guid _printerId = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private readonly X509Certificate2 _otherCertificate;
    private readonly X509Certificate2 _printerCertificate;
    private readonly DeviceCertificate _other;
    private readonly DeviceCertificate _printer;

    public DeviceAssertionTests()
    {
        _otherCertificate = TestCertificates.Create(_otherId, TimeSpan.FromDays(730), subject: $"CN=kilian-printer-{_otherId:D}");
        _printerCertificate = TestCertificates.Create(_printerId, TimeSpan.FromDays(730));
        _other = DeviceFor(_otherId, _otherCertificate);
        _printer = DeviceFor(_printerId, _printerCertificate);
    }

    public void Dispose()
    {
        _otherCertificate.Dispose();
        _printerCertificate.Dispose();
    }

    private static DeviceCertificate DeviceFor(Guid id, X509Certificate2? certificate) => new(
        id,
        certificate is null ? null : TestCertificates.Der(certificate),
        certificate is null ? null : TestCertificates.ThumbprintSha1(certificate));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The lookup of the other endpoints: only the other device is known.</summary>
    private Func<Guid, DeviceCertificate?> OtherLookup => id => id == _otherId ? _other : null;

    /// <summary>The lookup of the printer endpoints: only the printer is known.</summary>
    private Func<Guid, DeviceCertificate?> PrinterLookup => id => id == _printerId ? _printer : null;

    /// <summary>A lookup that knows both devices, so only the audience can tell the two apart.</summary>
    private Func<Guid, DeviceCertificate?> EverybodyLookup => id =>
        id == _otherId ? _other : id == _printerId ? _printer : null;

    private string OtherToken(
        X509Certificate2? signer = null,
        string? x5t = null,
        string? sub = null,
        Uri? aud = null,
        long? iat = null,
        long? exp = null) =>
        Token(signer ?? _otherCertificate, sub ?? _otherId.ToString("D"), aud ?? OtherAudienceUri, x5t, iat, exp);

    private string PrinterToken(Uri? aud = null) =>
        Token(_printerCertificate, _printerId.ToString("D"), aud ?? PrinterAudienceUri, x5t: null, iat: null, exp: null);

    private static string Token(X509Certificate2 signer, string sub, Uri aud, string? x5t, long? iat, long? exp, string alg = "RS256")
    {
        var issued = iat ?? Now.ToUnixTimeSeconds();
        var header = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["alg"] = alg,
            ["typ"] = "JWT",
            ["x5t"] = x5t ?? Base64Url(SHA1.HashData(signer.RawData)),
        });
        var payload = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["sub"] = sub,
            ["aud"] = aud.ToString(),
            ["iat"] = issued,
            ["exp"] = exp ?? issued + 120,
        });
        var signingInput = $"{Base64Url(Encoding.UTF8.GetBytes(header))}.{Base64Url(Encoding.UTF8.GetBytes(payload))}";
        using var rsa = signer.GetRSAPrivateKey()!;
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64Url(signature)}";
    }

    private DeviceAssertionResult ValidateOther(string token, DateTimeOffset? now = null, Func<Guid, DeviceCertificate?>? lookup = null) =>
        DeviceAssertion.Validate(token, OtherAudienceUri, lookup ?? OtherLookup, now ?? Now);

    // ----- accepted -----

    [Fact]
    public void A_other_assertion_for_the_other_audience_is_accepted()
    {
        var result = ValidateOther(OtherToken());

        Assert.True(result.Ok, result.Reason);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void A_printer_assertion_for_the_printer_audience_is_still_accepted()
    {
        var result = DeviceAssertion.Validate(PrinterToken(), PrinterAudienceUri, PrinterLookup, Now);

        Assert.True(result.Ok, result.Reason);
    }

    [Fact]
    public void A_other_assertion_within_the_clock_skew_is_accepted()
    {
        var iat = Now.ToUnixTimeSeconds() + 60;

        var result = ValidateOther(OtherToken(iat: iat, exp: iat + 120));

        Assert.True(result.Ok, result.Reason);
    }

    [Fact]
    public void An_assertion_that_lives_exactly_120_seconds_is_accepted()
    {
        var iat = Now.ToUnixTimeSeconds();

        var result = ValidateOther(OtherToken(iat: iat, exp: iat + 120));

        Assert.True(result.Ok, result.Reason);
    }

    [Fact]
    public void An_assertion_that_expired_less_than_60_seconds_ago_is_accepted()
    {
        var exp = Now.ToUnixTimeSeconds() - 59;

        var result = ValidateOther(OtherToken(iat: exp - 120, exp: exp));

        Assert.True(result.Ok, result.Reason);
    }

    // ----- audiences are kept apart -----

    [Fact]
    public void A_printer_assertion_presented_to_another_audience_is_refused()
    {
        // The realistic case: the other endpoint only knows the other device, so the printer's id finds no certificate.
        var result = ValidateOther(PrinterToken(aud: PrinterAudienceUri));

        Assert.False(result.Ok);
        Assert.NotNull(result.Reason);
    }

    [Fact]
    public void A_printer_assertion_is_refused_for_its_audience_even_when_the_lookup_knows_the_printer()
    {
        var result = ValidateOther(PrinterToken(), lookup: EverybodyLookup);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.WrongAudience, result.Reason);
    }

    [Fact]
    public void A_other_assertion_presented_to_the_printer_connector_is_refused()
    {
        var result = DeviceAssertion.Validate(OtherToken(), PrinterAudienceUri, PrinterLookup, Now);

        Assert.False(result.Ok);
        Assert.NotNull(result.Reason);
    }

    [Fact]
    public void A_other_assertion_is_refused_for_the_printer_audience_even_when_the_lookup_knows_the_other()
    {
        var result = DeviceAssertion.Validate(OtherToken(), PrinterAudienceUri, EverybodyLookup, Now);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.WrongAudience, result.Reason);
    }

    [Fact]
    public void An_assertion_that_names_the_other_audience_but_is_signed_by_a_printer_key_is_refused()
    {
        var token = Token(_printerCertificate, _otherId.ToString("D"), OtherAudienceUri, x5t: null, iat: null, exp: null);

        var result = ValidateOther(token);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.WrongThumbprint, result.Reason);
    }

    // ----- time -----

    [Fact]
    public void An_assertion_that_lives_longer_than_120_seconds_is_refused()
    {
        var iat = Now.ToUnixTimeSeconds();

        var result = ValidateOther(OtherToken(iat: iat, exp: iat + 121));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.LifetimeTooLong, result.Reason);
    }

    [Fact]
    public void An_assertion_issued_more_than_60_seconds_in_the_future_is_refused()
    {
        var iat = Now.ToUnixTimeSeconds() + 61;

        var result = ValidateOther(OtherToken(iat: iat, exp: iat + 120));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.IssuedInFuture, result.Reason);
    }

    [Fact]
    public void An_assertion_that_expired_more_than_60_seconds_ago_is_refused()
    {
        var exp = Now.ToUnixTimeSeconds() - 61;

        var result = ValidateOther(OtherToken(iat: exp - 120, exp: exp));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.Expired, result.Reason);
    }

    // ----- signature and certificate -----

    [Fact]
    public void A_signature_by_another_key_with_the_right_thumbprint_is_refused()
    {
        using var other = TestCertificates.Create(_otherId, subject: $"CN=kilian-printer-{_otherId:D}");

        var result = ValidateOther(OtherToken(signer: other, x5t: Base64Url(SHA1.HashData(_otherCertificate.RawData))));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.BadSignature, result.Reason);
    }

    [Fact]
    public void An_assertion_with_the_thumbprint_of_another_certificate_is_refused()
    {
        using var other = TestCertificates.Create(_otherId, subject: $"CN=kilian-printer-{_otherId:D}");

        var result = ValidateOther(OtherToken(signer: other));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.WrongThumbprint, result.Reason);
    }

    [Fact]
    public void An_expired_other_certificate_is_refused()
    {
        var later = new DateTimeOffset(_otherCertificate.NotAfter.ToUniversalTime(), TimeSpan.Zero).AddDays(1);

        var result = ValidateOther(OtherToken(iat: later.ToUnixTimeSeconds()), now: later);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.CertificateNotValid, result.Reason);
    }

    [Fact]
    public void A_certificate_that_is_not_yet_valid_is_refused()
    {
        var earlier = new DateTimeOffset(_otherCertificate.NotBefore.ToUniversalTime(), TimeSpan.Zero).AddDays(-1);

        var result = ValidateOther(OtherToken(iat: earlier.ToUnixTimeSeconds()), now: earlier);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.CertificateNotValid, result.Reason);
    }

    [Fact]
    public void A_device_without_a_certificate_refuses_every_assertion()
    {
        var result = ValidateOther(OtherToken(), lookup: id => DeviceFor(id, certificate: null));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.NoCertificate, result.Reason);
    }

    [Fact]
    public void An_unknown_device_is_refused()
    {
        var result = ValidateOther(OtherToken(sub: Guid.NewGuid().ToString("D")));

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.NoCertificate, result.Reason);
    }

    [Fact]
    public void The_lookup_is_asked_for_the_device_named_by_sub()
    {
        Guid? asked = null;

        ValidateOther(OtherToken(), lookup: id =>
        {
            asked = id;
            return _other;
        });

        Assert.Equal(_otherId, asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a token")]
    [InlineData("a.b.c")]
    [InlineData("a.b")]
    public void A_malformed_token_is_refused_without_throwing(string token)
    {
        var result = ValidateOther(token);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.Malformed, result.Reason);
    }

    [Theory]
    [InlineData("HS256")]
    [InlineData("RS384")]
    public void An_algorithm_other_than_RS256_is_refused(string alg)
    {
        var token = Token(_otherCertificate, _otherId.ToString("D"), OtherAudienceUri, x5t: null, iat: null, exp: null, alg: alg);

        var result = ValidateOther(token);

        Assert.False(result.Ok);
        Assert.Equal(DeviceAssertionReasons.WrongAlgorithm, result.Reason);
    }

    // ----- helpers of the printer wrappers -----

    [Fact]
    public void The_device_id_can_be_read_from_the_token_without_verifying_it()
    {
        Assert.True(DeviceAssertion.TryReadDeviceId(OtherToken(), out var id));
        Assert.Equal(_otherId, id);

        Assert.False(DeviceAssertion.TryReadDeviceId("garbage", out _));
        Assert.False(DeviceAssertion.TryReadDeviceId(OtherToken(sub: "not-a-guid"), out _));
    }

    [Fact]
    public void The_limits_and_reason_codes_are_the_ones_of_feature_011()
    {
        Assert.Equal(PrinterAssertion.ClockSkew, DeviceAssertion.ClockSkew);
        Assert.Equal(PrinterAssertion.MaxLifetime, DeviceAssertion.MaxLifetime);
        Assert.Equal(TimeSpan.FromSeconds(60), DeviceAssertion.ClockSkew);
        Assert.Equal(TimeSpan.FromSeconds(120), DeviceAssertion.MaxLifetime);

        Assert.Equal(PrinterAssertionReasons.Malformed, DeviceAssertionReasons.Malformed);
        Assert.Equal(PrinterAssertionReasons.WrongAlgorithm, DeviceAssertionReasons.WrongAlgorithm);
        Assert.Equal(PrinterAssertionReasons.NoCertificate, DeviceAssertionReasons.NoCertificate);
        Assert.Equal(PrinterAssertionReasons.CertificateNotValid, DeviceAssertionReasons.CertificateNotValid);
        Assert.Equal(PrinterAssertionReasons.WrongThumbprint, DeviceAssertionReasons.WrongThumbprint);
        Assert.Equal(PrinterAssertionReasons.WrongSubject, DeviceAssertionReasons.WrongSubject);
        Assert.Equal(PrinterAssertionReasons.WrongAudience, DeviceAssertionReasons.WrongAudience);
        Assert.Equal(PrinterAssertionReasons.Expired, DeviceAssertionReasons.Expired);
        Assert.Equal(PrinterAssertionReasons.LifetimeTooLong, DeviceAssertionReasons.LifetimeTooLong);
        Assert.Equal(PrinterAssertionReasons.IssuedInFuture, DeviceAssertionReasons.IssuedInFuture);
        Assert.Equal(PrinterAssertionReasons.BadSignature, DeviceAssertionReasons.BadSignature);
    }

    // ----- audience -----

    [Fact]
    public void The_audience_is_the_base_url_plus_the_route_prefix()
    {
        var audience = DeviceAudience.Resolve("https://kilian.test/some/path", allowRequestHost: false, "https://other.test", OtherConnectorPath);

        Assert.Equal(OtherAudienceUri, audience);
    }

    [Fact]
    public void The_printer_audience_through_the_shared_resolver_equals_the_printer_resolver()
    {
        var shared = DeviceAudience.Resolve("https://kilian.test", allowRequestHost: false, "https://other.test", DeviceAudience.PrinterConnectorPath);

        Assert.Equal(PrinterAudience.Resolve("https://kilian.test", false, "https://other.test"), shared);
        Assert.Equal(PrinterAudienceUri, shared);
    }

    [Fact]
    public void Without_a_base_url_the_audience_fails_closed_unless_the_test_auth_switch_is_on()
    {
        Assert.Null(DeviceAudience.Resolve(null, allowRequestHost: false, "https://kilian.test", OtherConnectorPath));
        Assert.Null(DeviceAudience.Resolve("  ", allowRequestHost: false, "https://kilian.test", OtherConnectorPath));
        Assert.Null(DeviceAudience.Resolve("not a url", allowRequestHost: true, "https://kilian.test", OtherConnectorPath));
        Assert.Equal(
            OtherAudienceUri,
            DeviceAudience.Resolve(null, allowRequestHost: true, "https://kilian.test", OtherConnectorPath));
    }
}
