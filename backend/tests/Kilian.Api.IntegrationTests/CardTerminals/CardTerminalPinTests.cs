using System.Net;
using System.Text.Json;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.CardTerminals;

/// <summary>
/// The menu PIN of a card terminal (feature 013, US3, T025): reveal (Admin only, <c>no-store</c>, recorded in the history), renewal with
/// the old PIN kept when the device is offline, and the privacy scan of SC-008 over the 010 and 013 endpoints.
/// </summary>
public sealed class CardTerminalPinTests : IDisposable
{
    private const string Url = "/api/card-terminals";
    private static int _nextAssetNumber = 2500;

    private readonly KilianFactory _factory = CardTerminalApi.NewFactory();
    private readonly CardTerminalApi _api;

    public CardTerminalPinTests() => _api = new CardTerminalApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private async Task<string> ETagOf(Guid id)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"{Url}/{id:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private async Task<string?> ActivePinVersion(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return (await db.CardTerminals.AsNoTracking().FirstAsync(t => t.Id == id)).PinVersion;
    }

    private async Task<string?> StoredPin(Guid id, string version) =>
        await _factory.Services.GetRequiredService<IPinStore>().ReadAsync(id, version);

    [Fact]
    public async Task RevealPin_AsAdmin_ReturnsFourDigitsNoStoreAndRecordsTheView()
    {
        var seeded = await _api.SeedTerminal("Solo PIN Anzeige");
        using var client = _factory.CreateClientAs(Caller.Admin);

        using var response = await client.GetAsync($"{Url}/{seeded.Id:D}/pin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var body = await ReadJson(response);
        var pin = body.GetProperty("pin").GetString()!;
        Assert.Matches("^[0-9]{4}$", pin);
        Assert.Equal(await StoredPin(seeded.Id, (await ActivePinVersion(seeded.Id))!), pin);

        var entries = await HistoryEntries(seeded.Id);
        var viewed = Assert.Single(entries, e => e.Event == "PinViewed");
        Assert.False(string.IsNullOrWhiteSpace(viewed.ActorName));
        Assert.DoesNotContain(pin, viewed.Changes);
    }

    [Fact]
    public async Task RevealPin_AsUser_Is403()
    {
        var seeded = await _api.SeedTerminal("Solo PIN Nutzer");
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync($"{Url}/{seeded.Id:D}/pin");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RenewPin_SetsANewPinOnTheDeviceAndKeepsHistory()
    {
        var seeded = await _api.SeedTerminal("Solo PIN Erneuern");
        var oldVersion = (await ActivePinVersion(seeded.Id))!;
        var oldPin = (await StoredPin(seeded.Id, oldVersion))!;
        var etag = await ETagOf(seeded.Id);
        using var client = _factory.CreateClientAs(Caller.Admin);

        using var response = await Send(client, HttpMethod.Post, $"{Url}/{seeded.Id:D}/pin", etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var newPin = (await ReadJson(response)).GetProperty("pin").GetString()!;
        Assert.Matches("^[0-9]{4}$", newPin);
        Assert.NotEqual(oldPin, newPin);

        var newVersion = await ActivePinVersion(seeded.Id);
        Assert.NotEqual(oldVersion, newVersion);
        Assert.Equal(newPin, await StoredPin(seeded.Id, newVersion!));
        var row = await Row(seeded.Id) ?? throw new InvalidOperationException("The terminal is gone.");
        Assert.Equal(newPin, _factory.Services.GetRequiredService<FakeSumUpClient>().ReaderPasscode(row.ReaderId));
        Assert.Contains(await HistoryEntries(seeded.Id), e => e.Event == "PinRenewed");
    }

    [Fact]
    public async Task RenewPin_WhileOffline_Is409AndTheOldPinStaysValid()
    {
        var seeded = await _api.SeedTerminal("Solo PIN Offline");
        var before = (await StoredPin(seeded.Id, (await ActivePinVersion(seeded.Id))!))!;
        _factory.Services.GetRequiredService<FakeSumUpClient>().UpdateReader(seeded.ReaderId, "OFFLINE", null, null);
        var etag = await ETagOf(seeded.Id);
        using var client = _factory.CreateClientAs(Caller.Admin);

        using var renew = await Send(client, HttpMethod.Post, $"{Url}/{seeded.Id:D}/pin", etag);

        Assert.Equal(HttpStatusCode.Conflict, renew.StatusCode);
        Assert.Equal("pinUnavailable", (await ReadJson(renew)).GetProperty("code").GetString());

        using var reveal = await client.GetAsync($"{Url}/{seeded.Id:D}/pin");
        Assert.Equal(before, (await ReadJson(reveal)).GetProperty("pin").GetString());
    }

    [Fact]
    public async Task RevealPin_BeforeAnyLock_Is409PinUnavailable()
    {
        var seeded = await _api.SeedTerminal("Solo Ohne Sperre", lockActive: false);
        using var client = _factory.CreateClientAs(Caller.Admin);

        using var response = await client.GetAsync($"{Url}/{seeded.Id:D}/pin");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("pinUnavailable", (await ReadJson(response)).GetProperty("code").GetString());
    }

    /// <summary>SC-008: no response of the 010 or 013 endpoints carries the current PIN, for an Admin or a User.</summary>
    [Fact]
    public async Task NoEndpoint_ExceptThePinEndpoints_ReturnsThePin()
    {
        var seeded = await _api.SeedTerminal("Solo Datenschutz");
        var pin = (await StoredPin(seeded.Id, (await ActivePinVersion(seeded.Id))!))!;
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Datenschutz " + Guid.NewGuid().ToString("N"));
        var account = await PosTestData.SeedAssetAccountAsync(_factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var register = await PosTestData.SeedRegisterAsync(_factory, location, account, "Kasse Datenschutz");
        await _api.Assign(register, seeded.Id);

        var urls = new[]
        {
            $"{Url}/{seeded.Id:D}",
            $"{Url}/{seeded.Id:D}/history",
            $"{Url}?includeInactive=true",
            "/api/registers",
            $"/api/registers/{register:D}",
            $"/api/registers/{register:D}/history",
            $"/api/pos/registers/{register:D}/card-terminal",
        };
        foreach (var caller in new[] { Caller.User, Caller.Admin })
        {
            using var client = _factory.CreateClientAs(caller);
            foreach (var url in urls)
            {
                using var response = await client.GetAsync(url);
                var text = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(text.Length == 0 ? "null" : text);
                Assert.False(ContainsPinValue(doc.RootElement, pin), $"{caller} {url} contains the PIN.");
            }
        }
    }

    private async Task<List<HistoryRow>> HistoryEntries(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var rows = await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == Kilian.Api.History.HistoryEntityType.CardTerminal && e.EntityId == id)
            .ToListAsync();
        return rows.Select(r => new HistoryRow(r.Event.ToString(), r.ActorName, r.Changes)).ToList();
    }

    private async Task<CardTerminal?> Row(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
    }

    private sealed record HistoryRow(string Event, string ActorName, string Changes);

    /// <summary>True when a property is named like a PIN or any string value equals the PIN.</summary>
    private static bool ContainsPinValue(JsonElement element, string pin) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() == pin,
        JsonValueKind.Array => element.EnumerateArray().Any(item => ContainsPinValue(item, pin)),
        JsonValueKind.Object => element.EnumerateObject().Any(p => string.Equals(p.Name, "pin", StringComparison.OrdinalIgnoreCase) || ContainsPinValue(p.Value, pin)),
        _ => false,
    };
}
