using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.StockLocations;

/// <summary>
/// A stock location used by an active register cannot be deactivated (FR-009a, contract <c>setStockLocationActive</c> 409
/// <c>usedByRegisters</c>); only active locations accept a register. Written before T038: red until the guard exists.
/// </summary>
public sealed class StockLocationRegisterTests : IClassFixture<KilianFactory>
{
    private const string Locations = "/api/stock-locations";
    private const string Registers = "/api/registers";

    private static int _nextAssetNumber = 2400;

    private readonly KilianFactory _factory;

    public StockLocationRegisterTests(KilianFactory factory) => _factory = factory;

    private static short NextAssetNumber() => (short)Interlocked.Increment(ref _nextAssetNumber);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch, HttpContent? content)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SetLocationActive(HttpClient client, Guid id, bool isActive, string etag) =>
        Send(client, HttpMethod.Put, $"{Locations}/{id}/active", etag, Json($"{{\"isActive\":{(isActive ? "true" : "false")}}}"));

    private static Task<HttpResponseMessage> SetRegisterActive(HttpClient client, Guid id, bool isActive, string etag) =>
        Send(client, HttpMethod.Put, $"{Registers}/{id}/active", etag, Json($"{{\"isActive\":{(isActive ? "true" : "false")}}}"));

    private static async Task<string> EtagOf(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private async Task<Guid> SeedRegisterOn(Guid locationId, string name) =>
        await PosTestData.SeedRegisterAsync(_factory, locationId, await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber()), name);

    [Fact]
    public async Task DeactivateLocation_UsedByActiveRegisters_RefusedWithAllNames()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager belegt"));
        var first = Unique("Kasse Lager 1");
        var second = Unique("Kasse Lager 2");
        await SeedRegisterOn(location, first);
        await SeedRegisterOn(location, second);

        var response = await SetLocationActive(admin, location, false, await EtagOf(admin, $"{Locations}/{location}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("usedByRegisters", problem.GetProperty("code").GetString());
        var names = problem.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Contains(first, names);
        Assert.Contains(second, names);
    }

    [Fact]
    public async Task DeactivateLocation_AllowedAgain_AfterTheRegisterMovedAway()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager verlassen"));
        var other = await PosTestData.SeedLocationAsync(_factory, Unique("Lager neu"));
        var register = await SeedRegisterOn(location, Unique("Kasse umziehen"));
        var registerEtag = await EtagOf(admin, $"{Registers}/{register}");

        var move = await Send(
            admin,
            HttpMethod.Put,
            $"{Registers}/{register}",
            registerEtag,
            Json($"{{\"name\":\"Kasse umgezogen\",\"locationId\":\"{other}\",\"accountId\":\"{await AccountOf(register)}\"}}"));
        var deactivate = await SetLocationActive(admin, location, false, await EtagOf(admin, $"{Locations}/{location}"));

        Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
    }

    [Fact]
    public async Task DeactivateLocation_AllowedAgain_AfterTheRegistersAreDeactivated()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager stillgelegt"));
        var register = await SeedRegisterOn(location, Unique("Kasse aus"));

        var deactivateRegister = await SetRegisterActive(admin, register, false, await EtagOf(admin, $"{Registers}/{register}"));
        var deactivateLocation = await SetLocationActive(admin, location, false, await EtagOf(admin, $"{Locations}/{location}"));

        Assert.Equal(HttpStatusCode.OK, deactivateRegister.StatusCode);
        Assert.Equal(HttpStatusCode.OK, deactivateLocation.StatusCode);
    }

    [Fact]
    public async Task Register_OnlyAcceptsActiveLocations()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager fuer Kasse"));
        var register = await SeedRegisterOn(location, Unique("Kasse Standort"));
        var inactive = await PosTestData.SeedLocationAsync(_factory, Unique("Lager inaktiv"));
        await PosTestData.ExecuteAsync(_factory, "UPDATE StockLocations SET IsActive = 0 WHERE Id = @id", ("@id", inactive));
        var account = await AccountOf(register);

        var response = await Send(
            admin,
            HttpMethod.Put,
            $"{Registers}/{register}",
            await EtagOf(admin, $"{Registers}/{register}"),
            Json($"{{\"name\":\"Kasse Standort\",\"locationId\":\"{inactive}\",\"accountId\":\"{account}\"}}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["inactive"], problem.GetProperty("errors").GetProperty("locationId").EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private async Task<Guid> AccountOf(Guid registerId)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT AccountId FROM Registers WHERE Id = @id";
        command.Parameters.AddWithValue("@id", registerId);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }
}
