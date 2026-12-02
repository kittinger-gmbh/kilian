using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.CardTerminals;

/// <summary>
/// <c>/api/card-terminals</c> (feature 013, US3, T024): pairing with the PIN sequence of research R3, name and pairing code rules, rename,
/// activation, removal, list filters and the status mapping. Each test starts a new host and database.
/// </summary>
public sealed class CardTerminalEndpointTests : IDisposable
{
    private const string Url = "/api/card-terminals";
    private static int _nextAssetNumber = 2400;

    private readonly KilianFactory _factory = CardTerminalApi.NewFactory();
    private readonly CardTerminalApi _api;

    public CardTerminalEndpointTests() => _api = new CardTerminalApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private HttpClient User() => _factory.CreateClientAs(Caller.User);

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

    private async Task<HttpResponseMessage> Pair(string name, string pairingCode)
        => await Admin().PostAsync(Url, Json(new { name, pairingCode }));

    private async Task<(Guid Id, string ETag, JsonElement Body)> PairOk(string name, string pairingCode)
    {
        using var response = await Pair(name, pairingCode);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJson(response);
        return (body.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, body);
    }

    private async Task<(string ETag, JsonElement Body)> Get(Guid id)
    {
        using var client = Admin();
        using var response = await client.GetAsync($"{Url}/{id:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (response.Headers.ETag!.Tag, await ReadJson(response));
    }

    private async Task<List<(string Event, string Changes)>> HistoryRows(Guid terminalId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var rows = await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == Kilian.Api.History.HistoryEntityType.CardTerminal && e.EntityId == terminalId)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .ToListAsync();
        return rows.Select(r => (r.Event.ToString(), r.Changes)).ToList();
    }

    private async Task<CardTerminal?> Row(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
    }

    private static short NextAssetNumber() => (short)Interlocked.Increment(ref _nextAssetNumber);

    [Fact]
    public async Task Pair_WithPairingCode_Returns201WithLockActiveAndHistory()
    {
        using var response = await Pair("Solo Theke", "TEST0001");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.NotNull(response.Headers.ETag);
        var body = await ReadJson(response);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal("Solo Theke", body.GetProperty("name").GetString());
        Assert.Equal("online", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("isActive").GetBoolean());
        Assert.True(body.GetProperty("menuLock").GetProperty("active").GetBoolean());
        Assert.Equal("active", body.GetProperty("menuLock").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("menuLock").GetProperty("error").ValueKind);

        // The fake got the PIN that the store's active version holds.
        var row = await Row(id);
        Assert.NotNull(row);
        Assert.NotNull(row.PinVersion);
        var pin = await _factory.Services.GetRequiredService<IPinStore>().ReadAsync(id, row.PinVersion);
        Assert.Equal(pin, _factory.Services.GetRequiredService<FakeSumUpClient>().ReaderPasscode(row.ReaderId));
        Assert.Contains(_factory.Services.GetRequiredService<FakeSumUpClient>().Calls, c => c.Operation == SumUpOperation.SetMenuLock && c.ReaderId == row.ReaderId);

        var events = (await HistoryRows(id)).Select(r => r.Event).ToList();
        Assert.Contains("Created", events);
        Assert.Contains("MenuLockActivated", events);
    }

    [Theory]
    [InlineData("", "required")]
    [InlineData("   ", "required")]
    public async Task Pair_BlankName_IsRequired(string name, string code)
    {
        using var response = await Pair(name, "TEST0010");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, Errors(await ReadJson(response), "name")[0]);
        Assert.False(_factory.Services.GetRequiredService<FakeSumUpClient>().HasReader("rdr_fake_TEST0010"));
    }

    [Fact]
    public async Task Pair_NameLongerThan60Characters_IsTooLong()
    {
        using var response = await Pair(new string('x', 61), "TEST0011");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("tooLong", Errors(await ReadJson(response), "name")[0]);
    }

    [Fact]
    public async Task Pair_DuplicateNameIgnoringCaseAndSpaces_IsDuplicateAndPairsNothing()
    {
        await PairOk("Solo Theke", "TEST0012");

        using var response = await Pair("solo theke ", "TEST0013");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("duplicate", Errors(await ReadJson(response), "name")[0]);
        Assert.False(_factory.Services.GetRequiredService<FakeSumUpClient>().HasReader("rdr_fake_TEST0013"));
    }

    [Theory]
    [InlineData("ABC", "format")]
    [InlineData("TEST00011234", "format")]
    [InlineData("TEST-0001", "format")]
    [InlineData("", "required")]
    public async Task Pair_PairingCodeOutsideFormat_IsRefused(string code, string expected)
    {
        using var response = await Pair("Solo Format " + code.Length, code);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expected, Errors(await ReadJson(response), "pairingCode")[0]);
    }

    [Fact]
    public async Task Pair_PairingCodeWithSpaces_IsAccepted()
    {
        var (_, _, body) = await PairOk("Solo Leerzeichen", "TEST 0014");

        Assert.Equal("Solo Leerzeichen", body.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Pair_UnknownPairingCode_Is409PairingCodeInvalidAndStoresNothing()
    {
        using var response = await Pair("Solo Falsch", "WRONG123");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("pairingCodeInvalid", (await ReadJson(response)).GetProperty("code").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        Assert.False(await db.CardTerminals.AnyAsync(t => t.Name == "Solo Falsch"));
    }

    private FakeSumUpClient Fake => _factory.Services.GetRequiredService<FakeSumUpClient>();

    private static int LockCalls(FakeSumUpClient fake) => fake.Calls.Count(c => c.Operation == SumUpOperation.SetMenuLock);

    private async Task<(string ETag, HttpResponseMessage Response)> PostMenuLock(Guid id)
    {
        var (etag, _) = await Get(id);
        using var client = Admin();
        return (etag, await Send(client, HttpMethod.Post, $"{Url}/{id:D}/menu-lock", etag));
    }

    private async Task<JsonElement> ActivateOk(Guid id)
    {
        var (_, response) = await PostMenuLock(id);
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await ReadJson(response);
        }
    }

    private async Task<HttpStatusCode> PinStatus(Guid id)
    {
        using var client = Admin();
        using var response = await client.GetAsync($"{Url}/{id:D}/pin");
        return response.StatusCode;
    }

    private static string State(JsonElement body) => body.GetProperty("menuLock").GetProperty("state").GetString()!;

    private static string? LockError(JsonElement body) => body.GetProperty("menuLock").GetProperty("error").GetString();

    [Fact]
    public async Task Pair_WithoutMenuLockSupport_Is201Unavailable_NoPinNoErrorNoLockHistory()
    {
        Fake.SetPairingOptions("TEST0015", menuLockSupport: false, failNext: null);

        var (id, _, body) = await PairOk("Solo Alt", "TEST0015");

        Assert.False(body.GetProperty("menuLock").GetProperty("active").GetBoolean());
        Assert.Equal("unavailable", State(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("menuLock").GetProperty("error").ValueKind);
        Assert.Equal("online", body.GetProperty("status").GetString());
        var row = await Row(id);
        Assert.Null(row!.PinVersion);
        Assert.Null(row.MenuLockError);
        Assert.Equal("unsupported", row.MenuLockSupport);
        Assert.Equal(HttpStatusCode.Conflict, await PinStatus(id));
        var events = (await HistoryRows(id)).Select(r => r.Event).ToList();
        Assert.DoesNotContain("MenuLockFailed", events);
        Assert.DoesNotContain("MenuLockActivated", events);
    }

    [Theory]
    [InlineData("TEST0031", "READER_OFFLINE", "readerOffline")]
    [InlineData("TEST0032", "READER_ACTION_FAILED", "actionFailed")]
    public async Task Pair_WithFailingLockRequest_Is201Unknown_ErrorStoredNoPin(string pairingCode, string failNext, string expected)
    {
        Fake.SetPairingOptions(pairingCode, menuLockSupport: null, failNext: failNext);

        var (id, _, body) = await PairOk("Solo Unklar " + pairingCode, pairingCode);

        Assert.Equal("unknown", State(body));
        Assert.Equal(expected, LockError(body));
        Assert.Equal("online", body.GetProperty("status").GetString());
        var row = await Row(id);
        Assert.Null(row!.PinVersion);
        Assert.Equal("unknown", row.MenuLockSupport);
        Assert.Equal(expected, row.MenuLockError);
        Assert.Equal(HttpStatusCode.Conflict, await PinStatus(id));
        var failed = Assert.Single(await HistoryRows(id), r => r.Event == "MenuLockFailed");
        Assert.Contains(expected, failed.Changes);
        Assert.DoesNotContain("pin\"", failed.Changes, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ActivateMenuLock_FromUnavailable_AfterSupportIsFlippedOn_TurnsTheLockOnWithAPin()
    {
        Fake.SetPairingOptions("TEST0016", menuLockSupport: false, failNext: null);
        var (id, _, _) = await PairOk("Solo Firmware", "TEST0016");
        Fake.UpdateReader("rdr_fake_TEST0016", null, null, true);

        var body = await ActivateOk(id);

        Assert.True(body.GetProperty("menuLock").GetProperty("active").GetBoolean());
        Assert.Equal("active", State(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("menuLock").GetProperty("error").ValueKind);
        Assert.NotNull(Fake.ReaderPasscode("rdr_fake_TEST0016"));
        var row = await Row(id);
        Assert.Equal("supported", row!.MenuLockSupport);
        Assert.NotNull(row.PinVersion);
        Assert.Equal(HttpStatusCode.OK, await PinStatus(id));
        Assert.Contains("MenuLockActivated", (await HistoryRows(id)).Select(r => r.Event));
    }

    [Fact]
    public async Task ActivateMenuLock_FromUnavailable_WhileStillUnsupported_StaysUnavailableWithoutHistory()
    {
        Fake.SetPairingOptions("TEST0033", menuLockSupport: false, failNext: null);
        var (id, _, _) = await PairOk("Solo Weiter Alt", "TEST0033");
        var before = (await HistoryRows(id)).Count;

        var body = await ActivateOk(id);

        Assert.Equal("unavailable", State(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("menuLock").GetProperty("error").ValueKind);
        Assert.Equal(before, (await HistoryRows(id)).Count);
        Assert.Equal(HttpStatusCode.Conflict, await PinStatus(id));
    }

    [Fact]
    public async Task ActivateMenuLock_FromUnknown_WithANonProvingFailure_StaysUnknownWithTheErrorAndHistory()
    {
        Fake.SetPairingOptions("TEST0034", menuLockSupport: null, failNext: "READER_OFFLINE");
        var (id, _, _) = await PairOk("Solo Noch Unklar", "TEST0034");
        Fake.UpdateReader("rdr_fake_TEST0034", null, null, null, "READER_ACTION_FAILED");

        var body = await ActivateOk(id);

        Assert.Equal("unknown", State(body));
        Assert.Equal("actionFailed", LockError(body));
        Assert.Equal(2, (await HistoryRows(id)).Count(r => r.Event == "MenuLockFailed"));
        Assert.Null((await Row(id))!.PinVersion);
    }

    [Fact]
    public async Task ActivateMenuLock_FromUnknown_OnceSumUpAccepts_IsActiveWithAPin()
    {
        Fake.SetPairingOptions("TEST0035", menuLockSupport: null, failNext: "READER_ACTION_FAILED");
        var (id, _, _) = await PairOk("Solo Dann Aktiv", "TEST0035");

        var body = await ActivateOk(id);

        Assert.Equal("active", State(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("menuLock").GetProperty("error").ValueKind);
        var row = await Row(id);
        Assert.Equal("supported", row!.MenuLockSupport);
        Assert.Null(row.MenuLockError);
        Assert.Equal(HttpStatusCode.OK, await PinStatus(id));
    }

    [Fact]
    public async Task ActivateMenuLock_FromUnavailable_WithANonProvingFailure_KeepsSupportAndStoresTheError()
    {
        Fake.SetPairingOptions("TEST0036", menuLockSupport: false, failNext: null);
        var (id, _, _) = await PairOk("Solo Alt Offline", "TEST0036");
        Fake.UpdateReader("rdr_fake_TEST0036", null, null, null, "READER_OFFLINE");

        var body = await ActivateOk(id);

        Assert.Equal("unavailable", State(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("menuLock").GetProperty("error").ValueKind);
        var row = await Row(id);
        Assert.Equal("unsupported", row!.MenuLockSupport);
        Assert.Equal("readerOffline", row.MenuLockError);
        Assert.Contains("MenuLockFailed", (await HistoryRows(id)).Select(r => r.Event));
    }

    [Fact]
    public async Task ActivateMenuLock_ForASupportedTerminalWithTheLockOff_TurnsItOn()
    {
        var seeded = await _api.SeedTerminal("Solo Sperre Aus", lockActive: false);
        var (etag, details) = await Get(seeded.Id);
        Assert.Equal("inactive", State(details));

        var body = await ActivateOk(seeded.Id);

        Assert.Equal("active", State(body));
        var row = await Row(seeded.Id);
        Assert.True(row!.MenuLockActive);
        Assert.NotNull(row.PinVersion);
        Assert.Equal("supported", row.MenuLockSupport);
        Assert.NotEqual(etag, (await Get(seeded.Id)).ETag);
    }

    [Fact]
    public async Task ActivateMenuLock_UnsupportedAnswerForAnActiveLock_KeepsTheLockAndThePinVersion()
    {
        var seeded = await _api.SeedTerminal("Solo Sperre Bleibt");
        var before = (await Row(seeded.Id))!.PinVersion;
        Fake.UpdateReader(seeded.ReaderId, null, null, false);

        var body = await ActivateOk(seeded.Id);

        Assert.Equal("unavailable", State(body));
        var row = await Row(seeded.Id);
        Assert.Equal("unsupported", row!.MenuLockSupport);
        Assert.True(row.MenuLockActive);
        Assert.Equal(before, row.PinVersion);
        Assert.Null(row.MenuLockError);
    }

    [Fact]
    public async Task ActivateMenuLock_UnknownTerminal_Is404_AndWithoutIfMatchIs428()
    {
        using var client = Admin();
        using var missing = await Send(client, HttpMethod.Post, $"{Url}/{Guid.NewGuid():D}/menu-lock", "\"x\"");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var seeded = await _api.SeedTerminal("Solo Ohne IfMatch", lockActive: false);
        using var noMatch = await Send(client, HttpMethod.Post, $"{Url}/{seeded.Id:D}/menu-lock");
        Assert.Equal(HttpStatusCode.PreconditionRequired, noMatch.StatusCode);
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("unknown")]
    public async Task RenewPin_WhileTheLockIsNotActive_Is409MenuLockUnavailable(string support)
    {
        var seeded = await _api.SeedTerminal("Solo Erneuern " + support, lockActive: false, support: support);
        var (etag, _) = await Get(seeded.Id);
        var calls = LockCalls(Fake);
        using var client = Admin();

        using var response = await Send(client, HttpMethod.Post, $"{Url}/{seeded.Id:D}/pin", etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("menuLockUnavailable", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(calls, LockCalls(Fake));
    }

    [Fact]
    public async Task RenewPin_WithAnInactiveSupportedLock_Is409MenuLockUnavailable_AndWhenActiveIs200()
    {
        var off = await _api.SeedTerminal("Solo Erneuern Aus", lockActive: false);
        var on = await _api.SeedTerminal("Solo Erneuern An");
        using var client = Admin();

        using var refused = await Send(client, HttpMethod.Post, $"{Url}/{off.Id:D}/pin", (await Get(off.Id)).ETag);
        using var renewed = await Send(client, HttpMethod.Post, $"{Url}/{on.Id:D}/pin", (await Get(on.Id)).ETag);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("menuLockUnavailable", (await ReadJson(refused)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
    }

    [Fact]
    public async Task RevealPin_WorksForAnUnavailableTerminalThatKeptAPin()
    {
        var seeded = await _api.SeedTerminal("Solo Pin Bleibt");
        Fake.UpdateReader(seeded.ReaderId, null, null, false);
        await ActivateOk(seeded.Id);

        Assert.Equal(HttpStatusCode.OK, await PinStatus(seeded.Id));
    }

    [Fact]
    public async Task Reads_ExposeAllFourLockStates_AndNeverSendALockRequest()
    {
        var active = await _api.SeedTerminal("Zustand Aktiv");
        var inactive = await _api.SeedTerminal("Zustand Inaktiv", lockActive: false);
        var unavailable = await _api.SeedTerminal("Zustand Nicht verfuegbar", lockActive: false, support: "unsupported");
        var unknown = await _api.SeedTerminal("Zustand Unbekannt", lockActive: false, support: "unknown");
        var calls = LockCalls(Fake);
        using var client = Admin();

        using var list = await client.GetAsync($"{Url}?includeInactive=true");
        var states = (await ReadJson(list)).EnumerateArray()
            .ToDictionary(t => t.GetProperty("id").GetGuid(), t => State(t));
        Fake.UpdateReader(unknown.ReaderId, null, null, true);
        foreach (var terminal in new[] { active, inactive, unavailable, unknown })
        {
            using var details = await client.GetAsync($"{Url}/{terminal.Id:D}");
            Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        }

        Assert.Equal("active", states[active.Id]);
        Assert.Equal("inactive", states[inactive.Id]);
        Assert.Equal("unavailable", states[unavailable.Id]);
        Assert.Equal("unknown", states[unknown.Id]);
        Assert.Equal(calls, LockCalls(Fake));
        Assert.Equal("unknown", (await Row(unknown.Id))!.MenuLockSupport);
        Assert.Equal("unsupported", (await Row(unavailable.Id))!.MenuLockSupport);
    }

    [Fact]
    public async Task LockError_IsOnlyReportedForTheStatesUnknownAndInactive()
    {
        var unknown = await _api.SeedTerminal("Fehler Unbekannt", lockActive: false, support: "unknown");
        var unavailable = await _api.SeedTerminal("Fehler Nicht verfuegbar", lockActive: false, support: "unsupported");
        var inactive = await _api.SeedTerminal("Fehler Inaktiv", lockActive: false);
        await PosTestData.ExecuteAsync(_factory, "UPDATE CardTerminals SET MenuLockError = 'timeout'");

        Assert.Equal("timeout", LockError((await Get(unknown.Id)).Body));
        Assert.Equal("timeout", LockError((await Get(inactive.Id)).Body));
        Assert.Null(LockError((await Get(unavailable.Id)).Body));
    }

    [Fact]
    public async Task Rename_WithIfMatch_RenamesAtSumUpAndInHistory()
    {
        var (id, etag, _) = await PairOk("Solo Alt Name", "TEST0017");
        using var client = Admin();

        using var response = await Send(client, HttpMethod.Put, $"{Url}/{id:D}", etag, Json(new { name = "Solo Neu" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        Assert.Equal("Solo Neu", (await ReadJson(response)).GetProperty("name").GetString());
        Assert.Contains(_factory.Services.GetRequiredService<FakeSumUpClient>().Calls, c => c.Operation == SumUpOperation.RenameReader);
        Assert.Contains("Changed", (await HistoryRows(id)).Select(r => r.Event));
    }

    [Fact]
    public async Task Rename_WithoutIfMatch_Is428_AndStaleIfMatchIs412()
    {
        var (id, etag, _) = await PairOk("Solo Konflikt", "TEST0018");
        using var client = Admin();

        using var missing = await Send(client, HttpMethod.Put, $"{Url}/{id:D}", null, Json(new { name = "Solo A" }));
        Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);

        using var first = await Send(client, HttpMethod.Put, $"{Url}/{id:D}", etag, Json(new { name = "Solo B" }));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var stale = await Send(client, HttpMethod.Put, $"{Url}/{id:D}", etag, Json(new { name = "Solo C" }));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task SetActive_DeactivatesAndReactivates()
    {
        var (id, etag, _) = await PairOk("Solo Aktiv", "TEST0019");
        using var client = Admin();

        using var off = await Send(client, HttpMethod.Put, $"{Url}/{id:D}/active", etag, Json(new { isActive = false }));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var offBody = await ReadJson(off);
        Assert.False(offBody.GetProperty("isActive").GetBoolean());
        Assert.Equal("inactive", offBody.GetProperty("status").GetString());

        using var on = await Send(client, HttpMethod.Put, $"{Url}/{id:D}/active", off.Headers.ETag!.Tag, Json(new { isActive = true }));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var onBody = await ReadJson(on);
        Assert.True(onBody.GetProperty("isActive").GetBoolean());
        Assert.Equal("online", onBody.GetProperty("status").GetString());

        var events = (await HistoryRows(id)).Select(r => r.Event).ToList();
        Assert.Contains("Deactivated", events);
        Assert.Contains("Reactivated", events);
    }

    [Fact]
    public async Task Delete_UnpairsAtSumUpDeletesPinAndReturns204()
    {
        var seeded = await _api.SeedTerminal("Solo Weg");
        var row = await Row(seeded.Id);
        var store = _factory.Services.GetRequiredService<IPinStore>();
        Assert.NotNull(await store.ReadAsync(seeded.Id, row!.PinVersion!));
        var (etag, _) = await Get(seeded.Id);
        using var client = Admin();

        using var response = await Send(client, HttpMethod.Delete, $"{Url}/{seeded.Id:D}", etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var fake = _factory.Services.GetRequiredService<FakeSumUpClient>();
        Assert.False(fake.HasReader(seeded.ReaderId));
        Assert.Contains(fake.Calls, c => c.Operation == SumUpOperation.DeleteReader && c.ReaderId == seeded.ReaderId);
        Assert.Null(await store.ReadAsync(seeded.Id, row.PinVersion!));
        Assert.Null(await Row(seeded.Id));
    }

    [Fact]
    public async Task Delete_WhileAssignedToRegisters_Is409TerminalAssignedNamingThem()
    {
        var seeded = await _api.SeedTerminal("Solo Gebunden");
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager " + Guid.NewGuid().ToString("N"));
        var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
        var register = await PosTestData.SeedRegisterAsync(_factory, location, account, "Kassa Gebunden");
        await _api.Assign(register, seeded.Id);
        var (etag, _) = await Get(seeded.Id);
        using var client = Admin();

        using var response = await Send(client, HttpMethod.Delete, $"{Url}/{seeded.Id:D}", etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal("terminalAssigned", body.GetProperty("code").GetString());
        Assert.Contains("Kassa Gebunden", body.GetProperty("registers").EnumerateArray().Select(r => r.GetString()));
        Assert.NotNull(await Row(seeded.Id));
    }

    [Fact]
    public async Task List_HidesInactiveByDefault_AndFiltersBySearch()
    {
        var active = await _api.SeedTerminal("Solo Theke Liste");
        var inactive = await _api.SeedTerminal("Solo Alt Liste", active: false);
        using var client = Admin();

        using var defaults = await client.GetAsync(Url);
        Assert.True(defaults.StatusCode == HttpStatusCode.OK, $"list answered {(int)defaults.StatusCode}: {await defaults.Content.ReadAsStringAsync()}");
        var names = (await ReadJson(defaults)).EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
        Assert.Contains("Solo Theke Liste", names);
        Assert.DoesNotContain("Solo Alt Liste", names);

        using var all = await client.GetAsync($"{Url}?includeInactive=true");
        var ids = (await ReadJson(all)).EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(inactive.Id, ids);

        using var search = await client.GetAsync($"{Url}?includeInactive=true&search=THEKE%20liste");
        var found = (await ReadJson(search)).EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([active.Id], found);
    }

    [Fact]
    public async Task Status_MapsOnlineOfflineBusyLockInactiveAndInactive()
    {
        var fake = _factory.Services.GetRequiredService<FakeSumUpClient>();
        var online = await _api.SeedTerminal("Status Online");
        var offline = await _api.SeedTerminal("Status Offline");
        var busy = await _api.SeedTerminal("Status Busy");
        var lockOff = await _api.SeedTerminal("Status Sperre", lockActive: false);
        var inactive = await _api.SeedTerminal("Status Inaktiv", active: false);

        // The status cache holds 10 s: the states are set before the first read of each terminal.
        fake.UpdateReader(offline.ReaderId, "OFFLINE", null, null);
        fake.UpdateReader(busy.ReaderId, null, "PROCESSING", null);

        using var client = Admin();
        using var response = await client.GetAsync($"{Url}?includeInactive=true");
        var statuses = (await ReadJson(response)).EnumerateArray()
            .ToDictionary(t => t.GetProperty("id").GetGuid(), t => t.GetProperty("status").GetString());

        Assert.Equal("online", statuses[online.Id]);
        Assert.Equal("offline", statuses[offline.Id]);
        Assert.Equal("busy", statuses[busy.Id]);
        Assert.Equal("lockInactive", statuses[lockOff.Id]);
        Assert.Equal("inactive", statuses[inactive.Id]);
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("unknown")]
    public async Task Status_OfATerminalWithoutProvenLockSupport_IsOnline_AndSendsNoLockRequest(string support)
    {
        var seeded = await _api.SeedTerminal("Status Ohne Beweis " + support, lockActive: false, support: support);
        var calls = LockCalls(Fake);
        using var client = Admin();

        using var response = await client.GetAsync($"{Url}/{seeded.Id:D}");

        Assert.Equal("online", (await ReadJson(response)).GetProperty("status").GetString());
        Assert.Equal(calls, LockCalls(Fake));
    }

    [Fact]
    public async Task UserCannotManageTerminals()
    {
        using var client = User();

        using var list = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        using var add = await client.PostAsync(Url, Json(new { name = "Solo Nutzer", pairingCode = "TEST0020" }));
        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        Assert.False(_factory.Services.GetRequiredService<FakeSumUpClient>().HasReader("rdr_fake_TEST0020"));
    }

    [Fact]
    public async Task Details_ContainTheDeviceAndTheHistoryStamps()
    {
        var (id, _, _) = await PairOk("Solo Details", "TEST0021");

        var (_, body) = await Get(id);

        Assert.Equal("virtual-solo", body.GetProperty("deviceModel").GetString());
        Assert.False(body.GetProperty("unpairedAtSumUp").GetBoolean());
        Assert.True(body.TryGetProperty("created", out _));
        Assert.True(body.TryGetProperty("lastChanged", out _));
        Assert.Equal(0, body.GetProperty("registers").GetArrayLength());
    }
}
