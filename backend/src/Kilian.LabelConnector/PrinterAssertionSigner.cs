using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Options;

namespace Kilian.LabelConnector;

/// <summary>
/// Makes the printer assertion sent in <c>Kilian-Printer-Assertion</c> (research R2, contracts/connector.md): a compact JWS signed with
/// RS256 by the printer certificate's key. Made fresh per call; the three base64url parts are written by hand, so no package is needed.
/// </summary>
public sealed class PrinterAssertionSigner
{
    /// <summary>The assertion is valid for this long after <c>iat</c>.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(120);

    private readonly X509Certificate2 _certificate;
    private readonly TimeProvider _time;
    private readonly string _headerPart;
    private readonly string _printerId;
    private readonly string _audience;

    public PrinterAssertionSigner(X509Certificate2 certificate, IOptions<ConnectorOptions> options, TimeProvider time)
    {
        _certificate = certificate;
        _time = time;
        if (!certificate.HasPrivateKey)
        {
            throw new InvalidOperationException("The printer certificate has no private key to sign the printer assertion with.");
        }

        var connector = options.Value;
        _printerId = Guid.Parse(connector.PrinterId).ToString("D");
        _audience = connector.KilianBaseUrl.TrimEnd('/') + "/api/printer-connector";
        var thumbprint = Base64Url(SHA1.HashData(certificate.RawData));
        _headerPart = Base64Url(Encoding.UTF8.GetBytes($$"""{"alg":"RS256","typ":"JWT","x5t":"{{thumbprint}}"}"""));
    }

    /// <summary>A fresh compact JWS (RS256) for the configured printer.</summary>
    public string Create()
    {
        var issuedAt = _time.GetUtcNow().ToUnixTimeSeconds();
        var expires = issuedAt + (long)Lifetime.TotalSeconds;
        var payload = $$"""{"sub":"{{_printerId}}","aud":"{{_audience}}","iat":{{issuedAt}},"exp":{{expires}}}""";
        var signingInput = $"{_headerPart}.{Base64Url(Encoding.UTF8.GetBytes(payload))}";

        using var rsa = _certificate.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("The printer certificate has no RSA private key.");
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64Url(signature)}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
