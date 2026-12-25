using System.Net;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// <c>PUT /api/printers/{id}/default</c> (feature 011, US3, T061; contracts/openapi.yaml setDefaultPrinter): with <c>If-Match</c>, the new
/// default and the old one change in one transaction, so exactly one label printer is the default; the call is idempotent for the current
/// default; both printers get a <c>Changed</c> history entry for <c>isDefault</c>.
/// </summary>
public sealed class PrinterDefaultTests : IDisposable
{
    private const string Url = "/api/printers";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterDefaultTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string DefaultUrl(Guid id) => $"{Url}/{id:D}/default";

    private static Task<HttpResponseMessage> PutDefault(HttpClient client, Guid id, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, DefaultUrl(id));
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

    /// <summary>The printer ids of the list marked as default.</summary>
    private static async Task<Guid[]> DefaultsInList(HttpClient client)
    {
        using var response = await client.GetAsync(Url);
        var printers = (await ReadJson(response)).EnumerateArray().ToList();
        return printers.Where(p => p.GetProperty("isDefault").GetBoolean()).Select(p => p.GetProperty("id").GetGuid()).ToArray();
    }

    private async Task<string[]> ChangedFieldsOf(Guid printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var rows = await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == HistoryEntityType.Printer && e.EntityId == printerId && e.Event == HistoryEvent.Changed)
            .ToListAsync();
        return rows.SelectMany(r => JsonDocument.Parse(r.Changes).RootElement.EnumerateArray().Select(c => c.GetProperty("field").GetString()!)).ToArray();
    }

    [Fact]
    public async Task SetDefault_MakesThePrinterDefaultAndClearsTheOldOneInOneStep()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var client = Admin();
        var etag = await ETagOf(client, target.Id);

        using var response = await PutDefault(client, target.Id, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.True((await ReadJson(response)).GetProperty("isDefault").GetBoolean());
        Assert.Equal([target.Id], await DefaultsInList(client));
        Assert.DoesNotContain(old.Id, await DefaultsInList(client));
    }

    [Fact]
    public async Task SetDefault_WritesAChangedEntryForIsDefaultOnBothPrinters()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var client = Admin();

        using var response = await PutDefault(client, target.Id, await ETagOf(client, target.Id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["isDefault"], await ChangedFieldsOf(target.Id));
        Assert.Equal(["isDefault"], await ChangedFieldsOf(old.Id));
    }

    [Fact]
    public async Task SetDefault_ForTheCurrentDefault_IsIdempotent()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        using var client = Admin();

        using var response = await PutDefault(client, printer.Id, await ETagOf(client, printer.Id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ReadJson(response)).GetProperty("isDefault").GetBoolean());
        Assert.Equal([printer.Id], await DefaultsInList(client));
        Assert.Empty(await ChangedFieldsOf(printer.Id));
    }

    [Fact]
    public async Task SetDefault_WithoutIfMatch_Is428()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var client = Admin();

        using var response = await PutDefault(client, target.Id, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal([old.Id], await DefaultsInList(client));
    }

    [Fact]
    public async Task SetDefault_WithStaleIfMatch_Is412AndChangesNothing()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var client = Admin();

        using var response = await PutDefault(client, target.Id, "\"stale\"");

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal([old.Id], await DefaultsInList(client));
        Assert.Empty(await ChangedFieldsOf(target.Id));
    }

    [Fact]
    public async Task SetDefault_UnknownPrinter_Is404()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        using var client = Admin();

        using var response = await PutDefault(client, Guid.CreateVersion7(), "\"any\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetDefault_ForAUser_Is403()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var target = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var admin = Admin();
        using var user = _factory.CreateClientAs(Caller.User);

        using var response = await PutDefault(user, target.Id, await ETagOf(admin, target.Id));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal([old.Id], await DefaultsInList(admin));
    }

    [Fact]
    public async Task SetDefault_OnATsp143_Is409NotLabelPrinter_AndChangesNothing()
    {
        var old = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var receipt = await _api.SeedPrinter("Bondrucker", isDefault: false, withCertificate: false, model: Kilian.Api.Printers.PrinterModel.TSP143);
        using var client = Admin();

        using var response = await PutDefault(client, receipt.Id, await ETagOf(client, receipt.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notLabelPrinter", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal([old.Id], await DefaultsInList(client));
    }
}
