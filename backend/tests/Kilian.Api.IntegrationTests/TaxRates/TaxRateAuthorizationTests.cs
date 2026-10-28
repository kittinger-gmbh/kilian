using System.Net;
using System.Net.Http.Json;
using System.Text;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.TaxRates;

/// <summary>401/403 matrix for the tax-rate endpoints (research R9). Users may read tax rates but not change them or see the history.</summary>
public sealed class TaxRateAuthorizationTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/tax-rates";
    private static int _next = 1000;

    private readonly KilianFactory _factory;

    public TaxRateAuthorizationTests(KilianFactory factory) => _factory = factory;

    private static decimal NextPercentage() => 1m + (Interlocked.Increment(ref _next) % 8000 / 100m);

    private async Task<(Guid Id, string ETag)> Seed()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var response = await admin.PostAsJsonAsync(Url, new { percentage = NextPercentage() });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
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
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.PostAsJsonAsync(Url, new { percentage = NextPercentage() });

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

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.Admin)]
    public async Task Put_OnTheItem_IsMethodNotAllowed(Caller caller)
    {
        var (id, etag) = await Seed();
        using var client = _factory.CreateClientAs(caller);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", etag, "{\"percentage\":5}"));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}
