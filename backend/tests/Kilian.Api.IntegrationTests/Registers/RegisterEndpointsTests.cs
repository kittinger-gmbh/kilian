using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Registers;

/// <summary>
/// <c>/api/registers</c> (US4; data-model "New: Registers", "RegisterStates"; research R3, R5). Written before T037: every case is red
/// until the endpoints exist. Accounts and locations are seeded with SQL (<see cref="PosTestData"/>) so the cases do not depend on T034.
/// </summary>
public sealed class RegisterEndpointsTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/registers";
    private const byte RegisterType = 9; // HistoryEntityType.Register

    private static int _nextAssetNumber = 2300;

    private readonly KilianFactory _factory;

    public RegisterEndpointsTests(KilianFactory factory) => _factory = factory;

    private static short NextAssetNumber() => (short)Interlocked.Increment(ref _nextAssetNumber);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private async Task<Guid> SeedLocation(string? name = null) => await PosTestData.SeedLocationAsync(_factory, name ?? Unique("Lager"));

    private async Task<Guid> SeedAsset() => await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());

    private async Task<(Guid Id, string ETag, JsonElement Body)> Create(HttpClient client, string name, Guid locationId, Guid accountId)
    {
        var response = await client.PostAsync(Url, Json(new { name, locationId, accountId }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJson(response);
        return (body.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, body);
    }

    private static async Task<int> ScalarAsync(KilianFactory factory, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Create_ReturnsBalanceZeroDayStatusNoneAndEtag()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();

        var response = await client.PostAsync(Url, Json(new { name = Unique("Kasse"), locationId = location, accountId = account }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.NotNull(response.Headers.ETag);
        var body = await ReadJson(response);
        Assert.True(body.GetProperty("isActive").GetBoolean());
        Assert.Equal(0m, body.GetProperty("balance").GetDecimal());
        Assert.Equal("none", body.GetProperty("dayStatus").GetString());
        Assert.Equal(location, body.GetProperty("location").GetProperty("id").GetGuid());
        Assert.Equal(account, body.GetProperty("account").GetProperty("id").GetGuid());
        Assert.Equal("asset", body.GetProperty("account").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Create_DuplicateNameIgnoringCaseAndSurroundingSpaces_Returns409NameTaken()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();
        var name = Unique("Eindeutig");
        await Create(client, $"  {name}  ", location, account);

        var response = await client.PostAsync(Url, Json(new { name = name.ToLowerInvariant(), locationId = location, accountId = account }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["nameTaken"], Errors(await ReadJson(response), "name"));
    }

    [Theory]
    [InlineData("", "required")]
    [InlineData("   ", "required")]
    public async Task Create_EmptyName_IsRequired(string name, string code)
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();

        var response = await client.PostAsync(Url, Json(new { name, locationId = location, accountId = account }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_NameLongerThan100Characters_IsTooLong_And100IsAccepted()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();

        var tooLong = await client.PostAsync(Url, Json(new { name = new string('K', 101), locationId = location, accountId = account }));
        var exactly = await client.PostAsync(Url, Json(new { name = new string('K', 100), locationId = location, accountId = account }));

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(tooLong), "name"));
        Assert.Equal(HttpStatusCode.Created, exactly.StatusCode);
    }

    [Fact]
    public async Task Create_UnknownLocation_RefusedNotFound()
    {
        using var client = Admin();
        var account = await SeedAsset();

        var response = await client.PostAsync(Url, Json(new { name = Unique("Kasse"), locationId = Guid.NewGuid(), accountId = account }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "locationId"));
    }

    [Fact]
    public async Task Create_InactiveLocation_RefusedInactive()
    {
        using var client = Admin();
        var location = await SeedLocation();
        await PosTestData.ExecuteAsync(_factory, "UPDATE StockLocations SET IsActive = 0 WHERE Id = @id", ("@id", location));
        var account = await SeedAsset();

        var response = await client.PostAsync(Url, Json(new { name = Unique("Kasse"), locationId = location, accountId = account }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "locationId"));
    }

    [Fact]
    public async Task Create_UnknownOrInactiveAccount_Refused()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var inactive = await SeedAsset();
        await PosTestData.ExecuteAsync(_factory, "UPDATE ProceedsAccounts SET IsActive = 0 WHERE Id = @id", ("@id", inactive));

        var unknown = await client.PostAsync(Url, Json(new { name = Unique("Kasse"), locationId = location, accountId = Guid.NewGuid() }));
        var deactivated = await client.PostAsync(Url, Json(new { name = Unique("Kasse"), locationId = location, accountId = inactive }));

        Assert.Equal(["notFound"], Errors(await ReadJson(unknown), "accountId"));
        Assert.Equal(["inactive"], Errors(await ReadJson(deactivated), "accountId"));
    }

    [Fact]
    public async Task Create_ProceedsAccount_RefusedAccountKind()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var rate = await PosTestData.SeedTaxRateAsync(_factory, 19m);
        var proceeds = await PosTestData.SeedProceedsAccountAsync(_factory, 4777, rate);

        var response = await client.PostAsync(Url, Json(new { name = Unique("Kasse"), locationId = location, accountId = proceeds }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["accountKind"], Errors(await ReadJson(response), "accountId"));
    }

    [Fact]
    public async Task TwoRegisters_OnTheSameLocationAndAccount_AreBothAccepted()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();

        var first = await Create(client, Unique("Kasse A"), location, account);
        var second = await Create(client, Unique("Kasse B"), location, account);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(0m, second.Body.GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task Update_WithoutIfMatch_Returns428()
    {
        using var client = Admin();
        var (id, _, _) = await Create(client, Unique("Kasse"), await SeedLocation(), await SeedAsset());

        var response = await Send(client, HttpMethod.Put, $"{Url}/{id}", null, Json(new { name = Unique("Neu"), locationId = await SeedLocation(), accountId = await SeedAsset() }));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Update_WithStaleIfMatch_Returns412_AndCurrentEtagSucceeds()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();
        var (id, etag, _) = await Create(client, Unique("Kasse"), location, account);
        var renamed = Json(new { name = Unique("Umbenannt"), locationId = location, accountId = account });
        Assert.Equal(HttpStatusCode.OK, (await Send(client, HttpMethod.Put, $"{Url}/{id}", etag, renamed)).StatusCode);

        var stale = await Send(client, HttpMethod.Put, $"{Url}/{id}", etag, Json(new { name = Unique("Veraltet"), locationId = location, accountId = account }));
        var current = await client.GetAsync($"{Url}/{id}");
        var currentEtag = current.Headers.ETag!.Tag;
        var fresh = await Send(client, HttpMethod.Put, $"{Url}/{id}", currentEtag, Json(new { name = Unique("Frisch"), locationId = location, accountId = account }));

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task Deactivate_WithOpenDay_RefusesDayOpen()
    {
        using var client = Admin();
        var (id, etag, _) = await Create(client, Unique("Kasse offen"), await SeedLocation(), await SeedAsset());
        var day = await PosTestData.SeedDayAsync(_factory, id, new DateOnly(2026, 3, 14));
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterStates SET OpenDayId = @d WHERE RegisterId = @r", ("@d", day), ("@r", id));

        var response = await Send(client, HttpMethod.Put, $"{Url}/{id}/active", etag, Json(new { isActive = false }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("dayOpen", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_WithTransactions_RefusesHasRegisterTransactions()
    {
        using var client = Admin();
        var (id, etag, _) = await Create(client, Unique("Kasse gebucht"), await SeedLocation(), await SeedAsset());
        var day = await PosTestData.SeedDayAsync(_factory, id, new DateOnly(2026, 3, 13));
        await PosTestData.SeedTransactionAsync(_factory, id, day, number: 1, total: 9.90m);
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterStates SET LastNumber = 1 WHERE RegisterId = @r", ("@r", id));

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{id}", etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("hasRegisterTransactions", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_Untouched_RemovesRegisterAndItsStateRow()
    {
        using var client = Admin();
        var (id, etag, _) = await Create(client, Unique("Kasse leer"), await SeedLocation(), await SeedAsset());

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{id}", etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await ScalarAsync(_factory, "SELECT COUNT(*) FROM Registers WHERE Id = @id", ("@id", id)));
        Assert.Equal(0, await ScalarAsync(_factory, "SELECT COUNT(*) FROM RegisterStates WHERE RegisterId = @id", ("@id", id)));
    }

    [Fact]
    public async Task AccountLocked_AfterTheFirstTransaction_ButLocationStillChangeable()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();
        var other = await SeedAsset();
        var otherLocation = await SeedLocation();
        var (id, _, _) = await Create(client, Unique("Kasse Konto"), location, account);
        var day = await PosTestData.SeedDayAsync(_factory, id, new DateOnly(2026, 3, 13));
        await PosTestData.SeedTransactionAsync(_factory, id, day, number: 1, total: 9.90m);
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterStates SET LastNumber = 1 WHERE RegisterId = @r", ("@r", id));
        var current = await client.GetAsync($"{Url}/{id}");
        var details = await ReadJson(current);
        var currentEtag = current.Headers.ETag!.Tag;

        var accountChange = await Send(client, HttpMethod.Put, $"{Url}/{id}", currentEtag, Json(new { name = details.GetProperty("name").GetString(), locationId = location, accountId = other }));
        var locationChange = await Send(client, HttpMethod.Put, $"{Url}/{id}", currentEtag, Json(new { name = details.GetProperty("name").GetString(), locationId = otherLocation, accountId = account }));

        Assert.Equal(HttpStatusCode.Conflict, accountChange.StatusCode);
        Assert.Equal("accountLocked", (await ReadJson(accountChange)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, locationChange.StatusCode);
        Assert.True(details.GetProperty("hasTransactions").GetBoolean());
    }

    [Fact]
    public async Task History_ListsCreatedChangedDeactivatedReactivated_AndDeletedKeepsItsRows()
    {
        using var client = Admin();
        var location = await SeedLocation();
        var account = await SeedAsset();
        var (id, etag, _) = await Create(client, Unique("Kasse Verlauf"), location, account);
        var renamed = await Send(client, HttpMethod.Put, $"{Url}/{id}", etag, Json(new { name = Unique("Verlauf neu"), locationId = location, accountId = account }));
        var renamedEtag = renamed.Headers.ETag!.Tag;
        var deactivated = await Send(client, HttpMethod.Put, $"{Url}/{id}/active", renamedEtag, Json(new { isActive = false }));
        var reactivated = await Send(client, HttpMethod.Put, $"{Url}/{id}/active", deactivated.Headers.ETag!.Tag, Json(new { isActive = true }));
        var history = await ReadJson(await client.GetAsync($"{Url}/{id}/history"));

        Assert.Equal(
            ["Reactivated", "Deactivated", "Changed", "Created"],
            history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray());

        var delete = await Send(client, HttpMethod.Delete, $"{Url}/{id}", reactivated.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var rows = await ScalarAsync(
            _factory,
            "SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = @t AND EntityId = @id AND Event = 4",
            ("@t", RegisterType), ("@id", id));
        Assert.Equal(1, rows);
    }
}
