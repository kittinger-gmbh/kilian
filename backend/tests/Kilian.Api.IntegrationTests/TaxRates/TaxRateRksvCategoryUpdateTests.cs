using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.TaxRates;

/// <summary>
/// <c>PUT /api/tax-rates/{id}/rksv-category</c> (feature 012, extension of T053): a rate created before any register was in operation can get
/// its RKSV category afterwards, also while a register is in operation. Optimistic concurrency like the other master data (If-Match, ETag).
/// Every test has its own database, because the "required" rule looks at every register of the database.
/// </summary>
public sealed class TaxRateRksvCategoryUpdateTests
{
    private const string Url = "/api/tax-rates";

    private static int _next = 6000;

    private static decimal Unique() => 1m + (Interlocked.Increment(ref _next) % 8000 / 100m);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, string body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}/rksv-category") { Content = Json(body) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PutCategory(HttpClient client, Guid id, string? category, string? ifMatch) =>
        Put(client, id, category is null ? "{\"rksvCategory\":null}" : $"{{\"rksvCategory\":{JsonSerializer.Serialize(category)}}}", ifMatch);

    private static async Task<(Guid Id, string ETag)> CreateRate(HttpClient client, string? category = null)
    {
        var percentage = Unique();
        var response = await client.PostAsJsonAsync(Url, new { percentage, rksvCategory = category });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static async Task<JsonElement[]> History(HttpClient client, Guid id) =>
        (await ReadJson(await client.GetAsync($"{Url}/{id}/history"))).EnumerateArray().ToArray();

    [Fact]
    public async Task SetsTheCategoryOfARateCreatedWithoutOne_NewETag_OneChangedEntry()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client);

        var response = await PutCategory(client, rate.Id, "reduced1", rate.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal("reduced1", body.GetProperty("rksvCategory").GetString());
        Assert.NotEqual(rate.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(response.Headers.ETag.Tag, body.GetProperty("etag").GetString());

        var entries = await History(client, rate.Id);
        Assert.Equal(["Changed", "Created"], entries.Select(e => e.GetProperty("event").GetString()!));
        var change = Assert.Single(entries[0].GetProperty("changes").EnumerateArray());
        Assert.Equal("rksvCategory", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("old").ValueKind);
        Assert.Equal("reduced1", change.GetProperty("new").GetString());

        var details = await ReadJson(await client.GetAsync($"{Url}/{rate.Id}"));
        Assert.Equal("reduced1", details.GetProperty("rksvCategory").GetString());
    }

    [Fact]
    public async Task ChangesAnExistingCategory_AlsoWhileARegisterIsInOperation()
    {
        using var factory = new KilianFactory();
        await FiscalTestData.SeedFiscalizedRegisterAsync(factory, "Kasse in Betrieb");
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client, "normal");

        var response = await PutCategory(client, rate.Id, "special", rate.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("special", (await ReadJson(response)).GetProperty("rksvCategory").GetString());
        var change = Assert.Single((await History(client, rate.Id))[0].GetProperty("changes").EnumerateArray());
        Assert.Equal("normal", change.GetProperty("old").GetString());
        Assert.Equal("special", change.GetProperty("new").GetString());
    }

    [Fact]
    public async Task ClearsTheCategory_WhileNoRegisterIsInOperation()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client, "zero");

        var response = await PutCategory(client, rate.Id, category: null, rate.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadJson(response)).GetProperty("rksvCategory").ValueKind);
    }

    [Theory]
    [InlineData("{\"rksvCategory\":null}")]
    [InlineData("{}")]
    [InlineData("{\"rksvCategory\":1}")]
    public async Task NullIsRefusedWithRequired_WhileARegisterIsInOperation_AndNothingChanges(string body)
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client, "normal");
        await FiscalTestData.SeedFiscalizedRegisterAsync(factory, "Kasse in Betrieb");

        var response = await Put(client, rate.Id, body, rate.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], (await ReadJson(response)).GetProperty("errors").GetProperty("rksvCategory").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Single(await History(client, rate.Id));
        Assert.Equal("normal", (await ReadJson(await client.GetAsync($"{Url}/{rate.Id}"))).GetProperty("rksvCategory").GetString());
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Normal")]
    [InlineData("")]
    public async Task AnUnknownValueIsRefusedWithInvalidValue(string category)
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client);

        var response = await PutCategory(client, rate.Id, category, rate.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], (await ReadJson(response)).GetProperty("errors").GetProperty("rksvCategory").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Single(await History(client, rate.Id));
    }

    [Fact]
    public async Task TheSameValue_WritesNothing_AndKeepsTheETag()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client, "reduced2");

        var response = await PutCategory(client, rate.Id, "reduced2", rate.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(rate.ETag, response.Headers.ETag!.Tag);
        Assert.Single(await History(client, rate.Id));
    }

    [Fact]
    public async Task ChecksExistenceThenIfMatchPresenceThenValueThenBody()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client);

        Assert.Equal(HttpStatusCode.NotFound, (await PutCategory(client, Guid.NewGuid(), "normal", null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await PutCategory(client, rate.Id, "normal", null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await PutCategory(client, rate.Id, "normal", "*")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await PutCategory(client, rate.Id, "normal", "\"0000000000000000\"")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await PutCategory(client, rate.Id, "A", null)).StatusCode);
        Assert.Single(await History(client, rate.Id));
    }

    [Fact]
    public async Task AStaleETagIsRefusedAfterAnotherChange()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client);
        Assert.Equal(HttpStatusCode.OK, (await PutCategory(client, rate.Id, "normal", rate.ETag)).StatusCode);

        var stale = await PutCategory(client, rate.Id, "zero", rate.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task ADeactivatedRateCanGetACategoryToo()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(client);
        var deactivate = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{rate.Id}/active") { Content = Json("{\"isActive\":false}") };
        deactivate.Headers.TryAddWithoutValidation("If-Match", rate.ETag);
        var deactivated = await client.SendAsync(deactivate);

        var response = await PutCategory(client, rate.Id, "normal", deactivated.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadJson(response)).GetProperty("isActive").GetBoolean());
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task NeedsThePermissionToManageTaxRates(Caller caller, HttpStatusCode expected)
    {
        using var factory = new KilianFactory();
        using var admin = factory.CreateClientAs(Caller.Admin);
        var rate = await CreateRate(admin);
        using var client = factory.CreateClientAs(caller);

        var response = await PutCategory(client, rate.Id, "normal", rate.ETag);

        Assert.Equal(expected, response.StatusCode);
    }
}
