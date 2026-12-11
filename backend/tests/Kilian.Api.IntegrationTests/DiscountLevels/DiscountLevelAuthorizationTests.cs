using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.DiscountLevels;

/// <summary>
/// 401/403 matrix of the discount level endpoints (FR-021, FR-049, US3-5). Every signed-in User reads the levels (to choose one for a
/// customer); only Admins change them.
/// </summary>
public sealed class DiscountLevelAuthorizationTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/discount-levels";

    private readonly KilianFactory _factory;

    public DiscountLevelAuthorizationTests(KilianFactory factory) => _factory = factory;

    private static int _sequence;

    private static string Unique(string prefix) => $"{prefix} {Interlocked.Increment(ref _sequence)} {Guid.NewGuid():N}";

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>A level created by an Admin through the API, so that its history exists.</summary>
    private async Task<(Guid Id, string ETag)> CreateLevelAsAdmin()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var response = await admin.PostAsJsonAsync(Url, new { name = Unique("Berechtigung"), percent = 5 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (json.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync(Url);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await CreateLevelAsAdmin();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{id}");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task History_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await CreateLevelAsAdmin();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{id}/history");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.PostAsJsonAsync(Url, new { name = Unique($"Rolle {caller}"), percent = 5 });

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.NoRole)]
    [InlineData(Caller.User)]
    public async Task Create_ByRefusedCaller_SavesNothing(Caller caller)
    {
        using var client = _factory.CreateClientAs(caller);
        var name = Unique($"Verweigert {caller}");

        await client.PostAsJsonAsync(Url, new { name, percent = 5 });

        using var admin = _factory.CreateClientAs(Caller.Admin);
        var list = await admin.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.DoesNotContain(name, await list.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Update_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, etag) = await CreateLevelAsAdmin();
        using var client = _factory.CreateClientAs(caller);
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}")
        {
            Content = Json(JsonSerializer.Serialize(new { name = Unique($"Geaendert {caller}"), percent = 6 })),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);

        var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.NoRole)]
    [InlineData(Caller.User)]
    public async Task Update_ByRefusedCaller_ChangesNothing(Caller caller)
    {
        var (id, etag) = await CreateLevelAsAdmin();
        using var client = _factory.CreateClientAs(caller);
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}")
        {
            Content = Json(JsonSerializer.Serialize(new { name = Unique("Nie"), percent = 99 })),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);

        await client.SendAsync(request);

        using var admin = _factory.CreateClientAs(Caller.Admin);
        var read = await admin.GetAsync($"{Url}/{id}");
        var json = await read.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(99m, json.GetProperty("percent").GetDecimal());
        Assert.False(json.GetProperty("name").GetString()!.StartsWith("Nie", StringComparison.Ordinal));
    }
}
