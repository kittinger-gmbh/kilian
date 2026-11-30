using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Kilian.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kilian.LabelConnector;

/// <summary>
/// The printer assertion the connector signs (research R2, contracts/connector.md, T012). This project cannot reference the API, so the
/// checks of the API's <c>PrinterAssertion.Validate</c> are repeated here by hand: header, claims, lifetime and the RS256 signature.
/// </summary>
public sealed class PrinterAssertionSignerTests : IDisposable
{
    private static readonly Guid PrinterId = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private const string BaseUrl = "https://kilian.test";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
    private readonly X509Certificate2 _certificate;
    private readonly PrinterAssertionSigner _signer;

    public PrinterAssertionSignerTests()
    {
        _certificate = TestCertificates.Create(PrinterId, now: _time.GetUtcNow());
        var options = new ConnectorOptions { KilianBaseUrl = BaseUrl, PrinterId = PrinterId.ToString("D") };
        _signer = new PrinterAssertionSigner(_certificate, Options.Create(options), _time);
    }

    public void Dispose() => _certificate.Dispose();

    private static byte[] FromBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '='));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static (JsonElement Header, JsonElement Payload, string SigningInput, byte[] Signature) Split(string jws)
    {
        var parts = jws.Split('.');
        Assert.Equal(3, parts.Length);
        return (
            JsonDocument.Parse(FromBase64Url(parts[0])).RootElement,
            JsonDocument.Parse(FromBase64Url(parts[1])).RootElement,
            $"{parts[0]}.{parts[1]}",
            FromBase64Url(parts[2]));
    }

    [Fact]
    public void The_header_names_RS256_JWT_and_the_base64url_sha1_thumbprint()
    {
        var (header, _, _, _) = Split(_signer.Create());

        Assert.Equal("RS256", header.GetProperty("alg").GetString());
        Assert.Equal("JWT", header.GetProperty("typ").GetString());
        Assert.Equal(Base64Url(SHA1.HashData(_certificate.RawData)), header.GetProperty("x5t").GetString());
    }

    [Fact]
    public void The_claims_name_the_printer_the_audience_and_a_120_second_lifetime()
    {
        var (_, payload, _, _) = Split(_signer.Create());

        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        Assert.Equal(PrinterId.ToString("D"), payload.GetProperty("sub").GetString());
        Assert.Equal($"{BaseUrl}/api/printer-connector", payload.GetProperty("aud").GetString());
        Assert.Equal(now, payload.GetProperty("iat").GetInt64());
        Assert.Equal(now + 120, payload.GetProperty("exp").GetInt64());
    }

    [Fact]
    public void A_base_url_with_a_trailing_slash_gives_the_same_audience()
    {
        var options = new ConnectorOptions { KilianBaseUrl = BaseUrl + "/", PrinterId = PrinterId.ToString("D") };
        var signer = new PrinterAssertionSigner(_certificate, Options.Create(options), _time);

        var (_, payload, _, _) = Split(signer.Create());

        Assert.Equal($"{BaseUrl}/api/printer-connector", payload.GetProperty("aud").GetString());
    }

    [Fact]
    public void The_signature_verifies_with_the_public_key_of_the_certificate()
    {
        var (_, _, signingInput, signature) = Split(_signer.Create());

        using var publicKey = _certificate.GetRSAPublicKey()!;
        Assert.True(publicKey.VerifyData(Encoding.ASCII.GetBytes(signingInput), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void Every_call_uses_the_injected_clock()
    {
        var first = Split(_signer.Create()).Payload.GetProperty("iat").GetInt64();

        _time.Advance(TimeSpan.FromSeconds(90));
        var second = Split(_signer.Create()).Payload.GetProperty("iat").GetInt64();

        Assert.Equal(first + 90, second);
    }

    [Fact]
    public void A_certificate_without_a_private_key_is_refused()
    {
        using var publicOnly = X509CertificateLoader.LoadCertificate(_certificate.RawData);

        Assert.Throws<InvalidOperationException>(() =>
            new PrinterAssertionSigner(publicOnly, Options.Create(new ConnectorOptions { KilianBaseUrl = BaseUrl, PrinterId = PrinterId.ToString("D") }), _time));
    }
}
