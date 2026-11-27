using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The test certificate endpoint <c>POST /api/test/printers/{id}/certificate</c> (feature 011, T048) in the flow of the E2E setup: create a
/// printer, get its test certificate, upload it, let the fake connect and report, and see the reported status in the list.
/// </summary>
public sealed class PrinterTestCertificateTests : IDisposable
{
    private readonly KilianFactory _factory = PrinterApi.NewFactory();

    public void Dispose() => _factory.Dispose();

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task CreatedCertificate_UploadedAndConnected_ShowsTheReportedStatus()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var create = await client.PostAsync("/api/printers", Json(new { name = "Laden", model = "LW450" }));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await ReadJson(create)).GetProperty("id").GetGuid();

        // The test certificate: DER, CN=kilian-printer-<id>, RSA 2048, valid one year; the fake keeps the private key.
        using var issued = await client.PostAsync($"/api/test/printers/{id:D}/certificate", null);
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.Equal("application/pkix-cert", issued.Content.Headers.ContentType!.MediaType);
        var der = await issued.Content.ReadAsByteArrayAsync();
        using var certificate = X509CertificateLoader.LoadCertificate(der);
        Assert.Equal($"CN=kilian-printer-{id:D}", certificate.Subject);
        Assert.Equal(2048, certificate.GetRSAPublicKey()!.KeySize);
        var validity = certificate.NotAfter.ToUniversalTime() - DateTime.UtcNow;
        Assert.InRange(validity.TotalDays, 360, 370);

        var connector = _factory.Services.GetRequiredService<FakeLabelConnector>();
        var held = connector.CertificateOf(id);
        Assert.NotNull(held);
        Assert.True(held.HasPrivateKey);
        Assert.Equal(certificate.Thumbprint, held.Thumbprint);

        // Upload with the ETag of the printer, as the dialog does.
        using var details = await client.GetAsync($"/api/printers/{id:D}");
        var etag = details.Headers.ETag!.Tag;
        using var upload = new HttpRequestMessage(HttpMethod.Put, $"/api/printers/{id:D}/certificate")
        {
            Content = Json(new { certificate = Convert.ToBase64String(der) }),
        };
        upload.Headers.TryAddWithoutValidation("If-Match", etag);
        using var uploaded = await client.SendAsync(upload);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Assert.Equal("notConnected", (await ReadJson(uploaded)).GetProperty("status").GetString());

        // The fake connects and reports ready.
        using var fake = await client.PostAsync($"/api/test/printers/{id:D}/fake", Json(new { connected = true, status = "ready" }));
        Assert.Equal(HttpStatusCode.NoContent, fake.StatusCode);

        using var list = await client.GetAsync("/api/printers");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var item = (await ReadJson(list)).EnumerateArray().Single(printer => printer.GetProperty("id").GetGuid() == id);
        Assert.Equal("ready", item.GetProperty("status").GetString());
    }

    [Fact]
    public async Task UnknownPrinter_HasNoCertificate()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        using var response = await client.PostAsync($"/api/test/printers/{Guid.NewGuid():D}/certificate", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
