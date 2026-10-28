using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.ProceedsAccounts;

/// <summary>401/403 matrix for the seven proceeds-account operations (research R9). Users may only read the list and one account.</summary>
public sealed class ProceedsAccountAuthorizationTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/proceeds-accounts";
    private static int _next = 4000;
    private static int _rate = 1000;

    private readonly KilianFactory _factory;

    public ProceedsAccountAuthorizationTests(KilianFactory factory) => _factory = factory;

    private static short NextNumber() => (short)(4100 + Interlocked.Increment(ref _next) % 300);

    private static object NewBody(Guid taxRateId) => new { accountNumber = NextNumber(), name = $"Konto {Guid.NewGuid():N}", taxRateId };

    private async Task<Guid> SeedRate()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var response = await admin.PostAsJsonAsync("/api/tax-rates", new { percentage = 1m + Interlocked.Increment(ref _rate) % 8000 / 100m });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<(Guid Id, string ETag)> Seed()
    {
        var rate = await SeedRate();
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var response = await admin.PostAsJsonAsync(Url, NewBody(rate));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (doc.RootElement.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch = null, string? json = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return request;
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        Assert.Equal(expected, (await client.GetAsync(Url)).StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var rate = await SeedRate();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.PostAsJsonAsync(Url, NewBody(rate));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await Seed();
        using var client = _factory.CreateClientAs(caller);

        Assert.Equal(expected, (await client.GetAsync($"{Url}/{id}")).StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Update_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, etag) = await Seed();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", etag, "{\"name\":\"Neu " + Guid.NewGuid().ToString("N") + "\"}"));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task SetActive_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, etag) = await Seed();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", etag, "{\"isActive\":false}"));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.NoContent)]
    public async Task Delete_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, etag) = await Seed();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", etag));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task History_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await Seed();
        using var client = _factory.CreateClientAs(caller);

        Assert.Equal(expected, (await client.GetAsync($"{Url}/{id}/history")).StatusCode);
    }
}
