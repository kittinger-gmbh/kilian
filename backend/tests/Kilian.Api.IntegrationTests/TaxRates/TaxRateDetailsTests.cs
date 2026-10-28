using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.TaxRates;

/// <summary>GET /api/tax-rates/{id} as TaxRateDetails (US5; data-model.md API views, FR-031).</summary>
public sealed class TaxRateDetailsTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/tax-rates";
    private const string AdminName = "Test Person";
    private static int _rate = 2000;

    private readonly KilianFactory _factory;
    private readonly CategoryApi _api;

    public TaxRateDetailsTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new CategoryApi(factory);
    }

    private async Task<(Guid Id, string ETag)> CreateRate(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(Url, new { percentage = 1m + Interlocked.Increment(ref _rate) % 8000 / 100m });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static async Task<Guid> CreateAccount(HttpClient client, Guid rateId, short number, string name)
    {
        var response = await client.PostAsJsonAsync(AccountsUrl, new { accountNumber = number, name, taxRateId = rateId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJson(response)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Get_ReturnsTheRateWithStampsAndItsAccountsByAccountNumber_ForAdmin()
    {
        using var admin = _api.Admin();
        var createdAt = _factory.Time.GetUtcNow();
        var (id, etag) = await CreateRate(admin);
        var second = await CreateAccount(admin, id, 4881, "Zweites Konto");
        var first = await CreateAccount(admin, id, 4880, "Erstes Konto");
        await CategoryApi.DeactivateAccount(admin, new Account(second, (await ReadJson(await admin.GetAsync($"{AccountsUrl}/{second}"))).GetProperty("etag").GetString()!));

        var response = await admin.GetAsync($"{Url}/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(id, json.GetProperty("id").GetGuid());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        Assert.Equal(2, json.GetProperty("proceedsAccountCount").GetInt32());
        Assert.Equal(json.GetProperty("etag").GetString(), response.Headers.ETag!.Tag);
        foreach (var stamp in new[] { "created", "lastChanged" })
        {
            Assert.Equal(createdAt, json.GetProperty(stamp).GetProperty("at").GetDateTimeOffset());
            Assert.Equal(AdminName, json.GetProperty(stamp).GetProperty("by").GetString());
        }

        var accounts = json.GetProperty("proceedsAccounts").EnumerateArray().ToArray();
        Assert.Equal([first, second], accounts.Select(a => a.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal([4880, 4881], accounts.Select(a => a.GetProperty("accountNumber").GetInt32()).ToArray());
        Assert.Equal(["Erstes Konto", "Zweites Konto"], accounts.Select(a => a.GetProperty("name").GetString()!).ToArray());
        Assert.Equal([true, false], accounts.Select(a => a.GetProperty("isActive").GetBoolean()).ToArray());
        Assert.False(string.IsNullOrEmpty(etag));
    }

    [Fact]
    public async Task Get_ForUser_OmitsBy()
    {
        using var admin = _api.Admin();
        var (id, _) = await CreateRate(admin);
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.GetAsync($"{Url}/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        foreach (var stamp in new[] { "created", "lastChanged" })
        {
            Assert.True(json.GetProperty(stamp).TryGetProperty("at", out _));
            Assert.False(json.GetProperty(stamp).TryGetProperty("by", out _));
        }

        Assert.DoesNotContain(AdminName, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_WithoutAccounts_ReturnsAnEmptyList_AndLastChangedFollowsTheStatusChange()
    {
        using var admin = _api.Admin();
        var (id, etag) = await CreateRate(admin);
        _factory.Time.Advance(TimeSpan.FromMinutes(5));
        var later = _factory.Time.GetUtcNow();
        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", etag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var json = await ReadJson(await admin.GetAsync($"{Url}/{id}"));

        Assert.Empty(json.GetProperty("proceedsAccounts").EnumerateArray());
        Assert.False(json.GetProperty("isActive").GetBoolean());
        Assert.Equal(later, json.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
        Assert.True(json.GetProperty("created").GetProperty("at").GetDateTimeOffset() < later);
    }

    [Fact]
    public async Task History_IsNewestFirst()
    {
        using var admin = _api.Admin();
        var (id, etag) = await CreateRate(admin);
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", etag, "{\"isActive\":false}"))).StatusCode);

        var history = await ReadJson(await admin.GetAsync($"{Url}/{id}/history"));

        Assert.Equal(["Deactivated", "Created"], Events(history));
    }

    [Fact]
    public async Task Get_UnknownId_Returns404()
    {
        using var admin = _api.Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }
}
