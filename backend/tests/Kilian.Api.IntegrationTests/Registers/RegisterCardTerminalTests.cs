using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.CardTerminals;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Registers;

/// <summary>
/// The card terminal of a register (feature 013, US3, T026): assignment through <c>PUT /api/registers/{id}</c> (active terminals only),
/// the <c>cardTerminal</c> summary in the register responses, the history field and the terminal of the payment screen.
/// </summary>
public sealed class RegisterCardTerminalTests : IDisposable
{
    private const string Url = "/api/registers";
    private static int _nextAssetNumber = 2600;

    private readonly KilianFactory _factory = CardTerminalApi.NewFactory();
    private readonly CardTerminalApi _api;

    public RegisterCardTerminalTests() => _api = new CardTerminalApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private async Task<(Guid Id, Guid LocationId, Guid AccountId)> SeedRegister(string name)
    {
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager " + Guid.NewGuid().ToString("N"));
        var account = await PosTestData.SeedAssetAccountAsync(_factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var id = await PosTestData.SeedRegisterAsync(_factory, location, account, name);
        return (id, location, account);
    }

    private async Task<(string ETag, JsonElement Body)> Get(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"{Url}/{id:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (response.Headers.ETag!.Tag, await ReadJson(response));
    }

    private async Task<HttpResponseMessage> PutRegister(HttpClient client, Guid id, string etag, Guid locationId, Guid accountId, string name, object? cardTerminalId)
    {
        var body = cardTerminalId is null
            ? new { name, locationId, accountId, cardTerminalId = (string?)null }
            : (object)new { name, locationId, accountId, cardTerminalId };
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id:D}") { Content = Json(body) };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Assign_ActiveTerminal_SavesTheTerminalAndItsHistoryField()
    {
        var terminal = await _api.SeedTerminal("Solo Kasse Eins");
        var (register, location, account) = await SeedRegister("Kasse Terminal Eins");
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var (etag, _) = await Get(admin, register);

        using var response = await PutRegister(admin, register, etag, location, account, "Kasse Terminal Eins", terminal.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        var body = await ReadJson(response);
        Assert.Equal(terminal.Id, body.GetProperty("cardTerminal").GetProperty("id").GetGuid());
        Assert.Equal("Solo Kasse Eins", body.GetProperty("cardTerminal").GetProperty("name").GetString());
        Assert.Equal("online", body.GetProperty("cardTerminal").GetProperty("status").GetString());

        var history = await HistoryChanges(register);
        Assert.Contains(history, c => c.Contains("\"cardTerminal\"") && c.Contains("Solo Kasse Eins"));
    }

    [Fact]
    public async Task SameTerminal_CanBeAssignedToTwoRegisters()
    {
        var terminal = await _api.SeedTerminal("Solo Geteilt");
        var (first, firstLocation, firstAccount) = await SeedRegister("Kasse Geteilt 1");
        var (second, secondLocation, secondAccount) = await SeedRegister("Kasse Geteilt 2");
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var (firstEtag, _) = await Get(admin, first);
        var (secondEtag, _) = await Get(admin, second);

        using var a = await PutRegister(admin, first, firstEtag, firstLocation, firstAccount, "Kasse Geteilt 1", terminal.Id);
        using var b = await PutRegister(admin, second, secondEtag, secondLocation, secondAccount, "Kasse Geteilt 2", terminal.Id);

        Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        Assert.Equal(HttpStatusCode.OK, b.StatusCode);
    }

    [Fact]
    public async Task InactiveTerminal_IsRefusedWithInactive()
    {
        var terminal = await _api.SeedTerminal("Solo Inaktiv Kasse", active: false);
        var (register, location, account) = await SeedRegister("Kasse Inaktiv");
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var (etag, _) = await Get(admin, register);

        using var response = await PutRegister(admin, register, etag, location, account, "Kasse Inaktiv", terminal.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("inactive", Errors(await ReadJson(response), "cardTerminalId")[0]);
    }

    [Fact]
    public async Task UnknownTerminal_IsRefusedWithNotFound()
    {
        var (register, location, account) = await SeedRegister("Kasse Unbekannt");
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var (etag, _) = await Get(admin, register);

        using var response = await PutRegister(admin, register, etag, location, account, "Kasse Unbekannt", Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("notFound", Errors(await ReadJson(response), "cardTerminalId")[0]);
    }

    [Fact]
    public async Task NullClearsTheTerminal()
    {
        var terminal = await _api.SeedTerminal("Solo Loeschen");
        var (register, location, account) = await SeedRegister("Kasse Loeschen");
        await _api.Assign(register, terminal.Id);
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var (etag, _) = await Get(admin, register);

        using var response = await PutRegister(admin, register, etag, location, account, "Kasse Loeschen", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadJson(response)).GetProperty("cardTerminal").ValueKind);
        Assert.Contains(await HistoryChanges(register), c => c.Contains("\"cardTerminal\"") && c.Contains("Solo Loeschen"));
    }

    [Fact]
    public async Task ListAndDetails_ShowTheTerminalSummary_ForRegisterViewers()
    {
        var terminal = await _api.SeedTerminal("Solo Anzeige");
        var (register, _, _) = await SeedRegister("Kasse Anzeige");
        await _api.Assign(register, terminal.Id);

        foreach (var caller in new[] { Caller.User, Caller.Admin })
        {
            using var client = _factory.CreateClientAs(caller);
            using var list = await client.GetAsync(Url);
            var item = (await ReadJson(list)).EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == register);
            Assert.Equal("Solo Anzeige", item.GetProperty("cardTerminal").GetProperty("name").GetString());

            var (_, details) = await Get(client, register);
            Assert.Equal(terminal.Id, details.GetProperty("cardTerminal").GetProperty("id").GetGuid());
            Assert.Equal("online", details.GetProperty("cardTerminal").GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task PaymentScreen_ShowsTheTerminalOrNull()
    {
        var terminal = await _api.SeedTerminal("Solo Zahlung");
        var (assigned, _, _) = await SeedRegister("Kasse Zahlung");
        var (unassigned, _, _) = await SeedRegister("Kasse Ohne");
        await _api.Assign(assigned, terminal.Id);
        using var user = _factory.CreateClientAs(Caller.User);

        using var withTerminal = await user.GetAsync($"/api/pos/registers/{assigned:D}/card-terminal");
        Assert.Equal(HttpStatusCode.OK, withTerminal.StatusCode);
        var summary = (await ReadJson(withTerminal)).GetProperty("terminal");
        Assert.Equal(terminal.Id, summary.GetProperty("id").GetGuid());
        Assert.Equal("Solo Zahlung", summary.GetProperty("name").GetString());

        using var without = await user.GetAsync($"/api/pos/registers/{unassigned:D}/card-terminal");
        Assert.Equal(HttpStatusCode.OK, without.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadJson(without)).GetProperty("terminal").ValueKind);
    }

    private async Task<List<string>> HistoryChanges(Guid registerId)
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var response = await admin.GetAsync($"{Url}/{registerId:D}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJson(response)).EnumerateArray().Select(e => e.GetProperty("changes").GetRawText()).ToList();
    }
}
