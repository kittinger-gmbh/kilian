using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The default invariant under concurrency (feature 011, US3, T062; research R3, R7): all printer writes run under the application lock
/// <c>printers</c>, so there is exactly one default label printer however the requests interleave.
/// </summary>
public sealed class PrinterDefaultRaceTests : IDisposable
{
    private const string Url = "/api/printers";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterDefaultRaceTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"{Url}/{id:D}");
        return response.Headers.ETag!.Tag;
    }

    private static Task<HttpResponseMessage> PutDefault(HttpClient client, Guid id, string ifMatch) =>
        Send(client, HttpMethod.Put, $"{Url}/{id:D}/default", ifMatch);

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string ifMatch) =>
        Send(client, HttpMethod.Delete, $"{Url}/{id:D}", ifMatch);

    /// <summary>The printers of the list: id and default mark.</summary>
    private static async Task<List<(Guid Id, bool IsDefault)>> List(HttpClient client)
    {
        using var response = await client.GetAsync(Url);
        return (await ReadJson(response)).EnumerateArray()
            .Select(p => (p.GetProperty("id").GetGuid(), p.GetProperty("isDefault").GetBoolean()))
            .ToList();
    }

    [Fact]
    public async Task ParallelCreateOfTheFirstPrinters_LeavesExactlyOneDefault()
    {
        using var admin = Admin();
        var names = new[] { "Laden", "Lager", "Theke", "Büro" };

        var responses = await Task.WhenAll(names.Select(name => admin.PostAsync(
            Url,
            new StringContent($"{{\"name\":\"{name}\",\"model\":\"LW450\"}}", Encoding.UTF8, "application/json"))));

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            response.Dispose();
        }

        var printers = await List(admin);
        Assert.Equal(names.Length, printers.Count);
        Assert.Single(printers, p => p.IsDefault);
    }

    [Fact]
    public async Task TwoAdminsSetTheSameDefaultWithTheSameETag_OneWins_OneGets412()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager", isDefault: false, withCertificate: false);
        using var first = Admin();
        using var second = Admin();
        var etag = await ETagOf(first, target.Id);

        var responses = await Task.WhenAll(PutDefault(first, target.Id, etag), PutDefault(second, target.Id, etag));

        var codes = responses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray();
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed], codes);
        foreach (var response in responses)
        {
            response.Dispose();
        }

        var printers = await List(first);
        Assert.Equal([target.Id], printers.Where(p => p.IsDefault).Select(p => p.Id).ToArray());
    }

    [Fact]
    public async Task TwoAdminsSetDifferentDefaultsWithTheirOriginalETags_LeaveExactlyOneDefault()
    {
        // With the old default's rowversion changing on the first change, the second request either wins as well (its target is untouched)
        // or is refused; what must hold in every interleaving is exactly one default and no 5xx.
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var b = await _api.SeedPrinter("Lager", isDefault: false, withCertificate: false);
        var c = await _api.SeedPrinter("Theke", isDefault: false, withCertificate: false);
        using var first = Admin();
        using var second = Admin();
        var etagB = await ETagOf(first, b.Id);
        var etagC = await ETagOf(second, c.Id);

        var responses = await Task.WhenAll(PutDefault(first, b.Id, etagB), PutDefault(second, c.Id, etagC));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.PreconditionFailed }));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var response in responses)
        {
            response.Dispose();
        }

        var printers = await List(first);
        Assert.Equal(3, printers.Count);
        Assert.Single(printers, p => p.IsDefault);
    }

    [Fact]
    public async Task SetDefaultAndDeleteOfAnotherPrinterInParallel_AreBothApplied_WithOneDefault()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var doomed = await _api.SeedPrinter("Alt", isDefault: false, withCertificate: false);
        var target = await _api.SeedPrinter("Lager", isDefault: false, withCertificate: false);
        using var first = Admin();
        using var second = Admin();
        var doomedETag = await ETagOf(first, doomed.Id);
        var targetETag = await ETagOf(second, target.Id);

        var responses = await Task.WhenAll(PutDefault(first, target.Id, targetETag), Delete(second, doomed.Id, doomedETag));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, responses[1].StatusCode);
        foreach (var response in responses)
        {
            response.Dispose();
        }

        var printers = await List(first);
        Assert.Equal(2, printers.Count);
        Assert.Equal([target.Id], printers.Where(p => p.IsDefault).Select(p => p.Id).ToArray());
    }

    [Fact]
    public async Task SetDefaultAndDeleteOfTheOldDefaultInParallel_LeaveAConsistentResult()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager", isDefault: false, withCertificate: false);
        using var first = Admin();
        using var second = Admin();
        var oldETag = await ETagOf(first, old.Id);
        var targetETag = await ETagOf(second, target.Id);

        var responses = await Task.WhenAll(PutDefault(first, target.Id, targetETag), Delete(second, old.Id, oldETag));

        // Either the delete came first (refused: the default with another printer present) or the set-default did (the delete's ETag is stale).
        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.PreconditionFailed });
        foreach (var response in responses)
        {
            response.Dispose();
        }

        var printers = await List(first);
        Assert.Equal(2, printers.Count);
        Assert.Equal([target.Id], printers.Where(p => p.IsDefault).Select(p => p.Id).ToArray());
    }
}
