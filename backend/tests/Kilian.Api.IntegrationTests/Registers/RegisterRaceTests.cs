using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Registers;

/// <summary>
/// Races around registers (research R6; FR-009a): a location deactivated while a register is created on or moved to it, a register
/// deactivated while its first sale is recorded (lock order register, then state), and two creates with the same name. The locks decide,
/// the loser gets 409, and no invariant breaks. Each scenario runs 20 times. Written before T037 and T038: red until they exist.
/// </summary>
public sealed class RegisterRaceTests : IClassFixture<KilianFactory>
{
    private const int Repetitions = 20;
    private const string Registers = "/api/registers";
    private const string Locations = "/api/stock-locations";

    private static int _nextAssetNumber = 2500;

    private readonly KilianFactory _factory;

    public RegisterRaceTests(KilianFactory factory) => _factory = factory;

    private static short NextAssetNumber() => (short)(2000 + Interlocked.Increment(ref _nextAssetNumber) % 1000);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static HttpRequestMessage Put(string url, string etag, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return request;
    }

    private static async Task<string> EtagOf(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private async Task<int> Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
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
    public async Task CreateRegister_ParallelWithDeactivatingItsLocation_NeverLeavesAnActiveRegisterOnAnInactiveLocation_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager Race"));
            var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
            var etag = await EtagOf(client, $"{Locations}/{location}");

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Registers, new { name = Unique("Kasse Race"), locationId = location, accountId = account }),
                () => client.SendAsync(Put($"{Locations}/{location}/active", etag, "{\"isActive\":false}")));

            var (create, deactivate) = (responses[0], responses[1]);
            var activeOnInactive = await Scalar(
                "SELECT COUNT(*) FROM Registers r JOIN StockLocations l ON l.Id = r.LocationId WHERE r.LocationId = @l AND r.IsActive = 1 AND l.IsActive = 0",
                ("@l", location));
            Assert.Equal(0, activeOnInactive);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // The register won: the deactivation must have been refused because of it.
                Assert.Equal(HttpStatusCode.Conflict, deactivate.StatusCode);
                Assert.Equal("usedByRegisters", (await ReadJson(deactivate)).GetProperty("code").GetString());
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
                Assert.Equal(0, await Scalar("SELECT COUNT(*) FROM Registers WHERE LocationId = @l", ("@l", location)));
            }
        }
    }

    [Fact]
    public async Task MoveRegister_ParallelWithDeactivatingTheTargetLocation_NeverLeavesAnActiveRegisterOnAnInactiveLocation_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var from = await PosTestData.SeedLocationAsync(_factory, Unique("Lager von"));
            var target = await PosTestData.SeedLocationAsync(_factory, Unique("Lager nach"));
            var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
            var name = Unique("Kasse Umzug");
            var register = await PosTestData.SeedRegisterAsync(_factory, from, account, name);
            var registerEtag = await EtagOf(client, $"{Registers}/{register}");
            var targetEtag = await EtagOf(client, $"{Locations}/{target}");

            var responses = await CategoryApi.Parallel(
                () => client.SendAsync(Put($"{Registers}/{register}", registerEtag, JsonSerializer.Serialize(new { name, locationId = target, accountId = account }))),
                () => client.SendAsync(Put($"{Locations}/{target}/active", targetEtag, "{\"isActive\":false}")));

            var (move, deactivate) = (responses[0], responses[1]);
            var activeOnInactive = await Scalar(
                "SELECT COUNT(*) FROM Registers r JOIN StockLocations l ON l.Id = r.LocationId WHERE r.Id = @r AND r.IsActive = 1 AND l.IsActive = 0",
                ("@r", register));
            Assert.Equal(0, activeOnInactive);
            if (move.StatusCode == HttpStatusCode.OK)
            {
                Assert.Equal(HttpStatusCode.Conflict, deactivate.StatusCode);
                Assert.Equal("usedByRegisters", (await ReadJson(deactivate)).GetProperty("code").GetString());
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, move.StatusCode);
                Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            }
        }
    }

    [Fact]
    public async Task DeactivateRegister_ParallelWithItsFirstSale_NeverLeavesAnInactiveRegisterWithAnOpenDay_AndNeverDeadlocks_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager Verkauf"));
            var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
            var register = await PosTestData.SeedRegisterAsync(_factory, location, account, Unique("Kasse Verkauf"));
            var etag = await EtagOf(client, $"{Registers}/{register}");

            var responses = await CategoryApi.Parallel(
                () => client.SendAsync(Put($"{Registers}/{register}/active", etag, "{\"isActive\":false}")),
                async () =>
                {
                    var recorded = await RecordFirstSaleAsync(register);
                    return new HttpResponseMessage(recorded ? HttpStatusCode.Created : HttpStatusCode.Conflict);
                });

            var (deactivate, sale) = (responses[0], responses[1]);
            var inactiveWithOpenDay = await Scalar(
                "SELECT COUNT(*) FROM Registers r JOIN RegisterStates s ON s.RegisterId = r.Id WHERE r.Id = @r AND r.IsActive = 0 AND s.OpenDayId IS NOT NULL",
                ("@r", register));
            Assert.Equal(0, inactiveWithOpenDay);
            if (sale.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(HttpStatusCode.Conflict, deactivate.StatusCode);
                Assert.Equal("dayOpen", (await ReadJson(deactivate)).GetProperty("code").GetString());
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            }
        }
    }

    [Fact]
    public async Task CreateRegister_ParallelWithTheSameName_OneCreatedOneNameTaken_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager Name"));
            var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
            var name = Unique("Kasse Doppelt");

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Registers, new { name, locationId = location, accountId = account }),
                () => client.PostAsJsonAsync(Registers, new { name = name.ToUpperInvariant(), locationId = location, accountId = account }));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.Created);
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
            Assert.Equal(
                ["nameTaken"],
                (await ReadJson(loser)).GetProperty("errors").GetProperty("name").EnumerateArray().Select(e => e.GetString()!).ToArray());
            Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM Registers WHERE NameKey = @n", ("@n", name.ToUpperInvariant())));
        }
    }

    /// <summary>
    /// What a first sale does to the register rows, in the lock order of research R6 (register, then state): refused when the register is
    /// inactive, otherwise the day is opened. Returns whether the sale was recorded.
    /// </summary>
    private async Task<bool> RecordFirstSaleAsync(Guid registerId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var register = await db.LockRegisterAsync(registerId, CancellationToken.None);
            var state = await db.LockStateAsync(registerId, CancellationToken.None);
            if (register is not { IsActive: true } || state is null)
            {
                return false;
            }

            var day = new RegisterDay { RegisterId = registerId, Date = new DateOnly(2026, 3, 14), OpenedAt = DateTimeOffset.UtcNow };
            db.RegisterDays.Add(day);
            await db.SaveChangesAsync();
            state.OpenDayId = day.Id;
            state.LastNumber = 1;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        });
    }
}
