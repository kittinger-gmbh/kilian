using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Principles III and IV for inventory runs (plan "Constitution check", pattern <c>Stock/StockPrivacyAndLoggingTests.cs</c>): the actors' ids
/// are never serialized, the structured logs carry one line per action (<c>InventoryRun {Id} {Event} {EntryCount} {ArticleCount}</c>), one
/// line per refusal with its <c>Code</c>, one line per scan or entry with its outcome only, and no names, EANs, quantities or valuations of
/// individual articles.
/// </summary>
public sealed partial class InventoryPrivacyAndLoggingTests : IClassFixture<KilianFactory>
{
    private const string LogCategory = "Kilian.Api.Inventory";
    private const string AdminOid = UserOid; // the default token of Admin and User (StockApi)
    private const string OtherOid = "22222222-2222-2222-2222-222222222222";
    private const string AdminName = "Test Person";
    private const string FormatKey = "{OriginalFormat}";

    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public InventoryPrivacyAndLoggingTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private sealed record LogEntry(string Category, LogLevel Level, string Text, Dictionary<string, string> Values);

    private sealed class CapturingProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = new Dictionary<string, string>();
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                    {
                        values[pair.Key] = pair.Value?.ToString() ?? "";
                    }
                }

                entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception) + exception, values));
            }
        }
    }

    /// <summary>
    /// The text and values of a log line for the leak checks. Request durations are left out: they are random numbers
    /// ("112.3415ms") that can contain the digits of a test quantity or valuation by chance.
    /// </summary>
    private static string AllText(LogEntry entry) =>
        Durations().Replace(entry.Text, "<duration>")
        + " "
        + string.Join(' ', entry.Values.Where(v => v.Key != "ElapsedMilliseconds").Select(v => v.Key + "=" + Durations().Replace(v.Value, "<duration>")));

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+(\.\d+)?ms\b")]
    private static partial System.Text.RegularExpressions.Regex Durations();

    /// <summary>The structured values of a log line without the message template.</summary>
    private static Dictionary<string, string> Values(LogEntry entry) =>
        entry.Values.Where(v => v.Key != FormatKey).ToDictionary(v => v.Key, v => v.Value);

    private HttpClient Bearer(HttpClient client, TokenOptions options)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(options));
        return client;
    }

    private static JsonObject EntryBody(Guid id, Guid articleId, string quantity, string valuation) => new()
    {
        ["id"] = id.ToString(),
        ["articleId"] = articleId.ToString(),
        ["quantity"] = JsonNode.Parse(quantity),
        ["valuation"] = JsonNode.Parse(valuation),
    };

    [Fact]
    public async Task Responses_NeverCarryAnActorId_ForAdminsOrUsers()
    {
        using var admin = _api.Admin();
        using var user = _api.Stock.OtherUser(OtherOid);
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed, null, ean);
        var openLocation = (await _api.Stock.CreateLocation(admin)).Id;
        var closedLocation = (await _api.Stock.CreateLocation(admin)).Id;
        var open = await _api.CreateRun(openLocation, InventoryApi.Today, admin);
        var closed = await _api.CreateRun(closedLocation, InventoryApi.Yesterday, admin);

        // The user counts in the open run; the admin closes the other one (its cutoff has passed).
        var scan = await _api.Scan(user, open.Id, Guid.CreateVersion7(), ean);
        Assert.Equal(HttpStatusCode.Created, scan.StatusCode);
        var closing = await _api.Close(admin, closed.Id, closed.ETag);
        Assert.Equal(HttpStatusCode.OK, closing.StatusCode);

        var bodies = new List<string>
        {
            open.Body.GetRawText(),
            await scan.Content.ReadAsStringAsync(),
            await closing.Content.ReadAsStringAsync(),
            await admin.GetStringAsync(InventoryApi.RunsUrl),
            await user.GetStringAsync(InventoryApi.RunsUrl),
            await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}"),
            await user.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}"),
            await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}/history"),
            await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}/entries"),
            await user.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}/entries"),
            await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}/evaluation"),
            await user.GetStringAsync($"{InventoryApi.RunsUrl}/{open.Id}/lookup?ean={ean}"),
            await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{closed.Id}/booking-preview"),
            await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{closed.Id}/history"),
        };

        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain(AdminOid, body);
            Assert.DoesNotContain(OtherOid, body);
            Assert.DoesNotContain("createdById", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("lastChangedById", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("actorId", body, StringComparison.OrdinalIgnoreCase);
        });
        // The names are shown to the people who may see them; only the ids stay out of the responses.
        Assert.Contains(AdminName, bodies[0]);
    }

    [Fact]
    public async Task EveryAction_LogsOneLine_WithIdEventAndCounts_AndEveryRefusalItsCode_AndEveryScanItsOutcome()
    {
        var provider = new CapturingProvider();
        using var capture = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        using var admin = Bearer(capture.CreateClient(), TestJwt.For(Caller.Admin));
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        await _api.Stock.CreateArticle(admin, seed, null, ean);
        var location = (await _api.Stock.CreateLocation(admin)).Id;
        var yesterdayLocation = (await _api.Stock.CreateLocation(admin)).Id;
        var deletedLocation = (await _api.Stock.CreateLocation(admin)).Id;
        var inactiveLocation = await _api.Stock.CreateLocation(admin);
        Assert.Equal(HttpStatusCode.OK, (await _api.Stock.DeactivateLocation(admin, inactiveLocation.Id, inactiveLocation.ETag)).StatusCode);

        // Created, a scan (saved), an unknown EAN (refused), a too early close (refused), a closed run, a deleted empty run.
        var open = await _api.CreateRun(location, InventoryApi.Today, admin);
        var scanned = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, open.Id, scanned, ean)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _api.Scan(admin, open.Id, Guid.CreateVersion7(), ArticleApi.NewEan())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _api.Close(admin, open.Id, await _api.ETagOf(admin, open.Id))).StatusCode);

        var closed = await _api.CreateRun(yesterdayLocation, InventoryApi.Yesterday, admin);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, closed.Id, Guid.CreateVersion7(), ean)).StatusCode);
        var closing = await _api.Close(admin, closed.Id, await _api.ETagOf(admin, closed.Id));
        Assert.Equal(HttpStatusCode.OK, closing.StatusCode);

        var empty = await _api.CreateRun(deletedLocation, InventoryApi.Today, admin);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete(admin, empty.Id, empty.ETag)).StatusCode);

        // Refusals of the create: a second unbooked run of the location, and an inactive location.
        Assert.Equal(HttpStatusCode.Conflict, (await _api.Create(admin, InventoryApi.Input(location, InventoryApi.Today))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _api.Create(admin, InventoryApi.Input(inactiveLocation.Id, InventoryApi.Today))).StatusCode);

        var entries = provider.Entries.Where(e => e.Category == LogCategory).ToArray();
        Assert.All(entries, entry => Assert.StartsWith("InventoryRun", entry.Text));

        // One Information line per action, with the id, the event and the counts of the run.
        var actions = new (Guid Id, string Event, int EntryCount, int ArticleCount)[]
        {
            (open.Id, "Created", 0, 0),
            (closed.Id, "Created", 0, 0),
            (closed.Id, "Closed", 1, 1),
            (empty.Id, "Created", 0, 0),
            (empty.Id, "Deleted", 0, 0),
        };
        foreach (var action in actions)
        {
            var matches = entries.Where(e => Values(e).GetValueOrDefault("Id") == action.Id.ToString()
                && Values(e).GetValueOrDefault("Event") == action.Event
                && !Values(e).ContainsKey("Code")).ToArray();
            Assert.True(matches.Length == 1, $"{action.Event} {action.Id}: {matches.Length} lines");
            var values = Values(matches[0]);
            Assert.Equal(action.EntryCount.ToString(), values.GetValueOrDefault("EntryCount"));
            Assert.Equal(action.ArticleCount.ToString(), values.GetValueOrDefault("ArticleCount"));
        }

        // A scan logs its outcome and the id only: no EAN, no name, no quantity.
        var scans = entries.Where(e => Values(e).GetValueOrDefault("Id") == open.Id.ToString() && Values(e).ContainsKey("Outcome")).ToArray();
        Assert.Equal(["saved", "noArticle"], scans.Select(s => Values(s)["Outcome"]).ToArray());
        Assert.All(scans, scan => Assert.Equal(["Id", "Outcome"], Values(scan).Keys.Order().ToArray()));

        // Refusals carry the code, and the run id where the run is stored.
        var refusals = new (Guid? Id, string Event, string Code)[]
        {
            (open.Id, "Closed", "tooEarly"),
            (null, "Created", "runExists"),
            (null, "Created", "inactive"),
        };
        foreach (var refusal in refusals)
        {
            var matches = entries.Where(e => Values(e).GetValueOrDefault("Code") == refusal.Code
                && Values(e).GetValueOrDefault("Event") == refusal.Event
                && (refusal.Id is null
                    ? !Values(e).ContainsKey("Id")
                    : Values(e).GetValueOrDefault("Id") == refusal.Id.Value.ToString())).ToArray();
            Assert.True(matches.Length == 1, $"{refusal.Event} {refusal.Code}: {matches.Length} lines");
        }
    }

    [Fact]
    public async Task NoLine_CarriesVendorLocationArticleNameEanOrQuantityOrValuation_NorAnyActorNameOrId()
    {
        var provider = new CapturingProvider();
        using var capture = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        using var admin = Bearer(capture.CreateClient(), TestJwt.For(Caller.Admin));
        var secrets = new List<string>();
        string Secret(string prefix)
        {
            var value = $"{prefix} {Guid.NewGuid():N}";
            secrets.Add(value);
            return value;
        }

        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var vendorName = Secret("Lieferant");
        var renamed = await admin.SendAsync(Json(HttpMethod.Put, $"/api/vendors/{seed.VendorId}", new JsonObject { ["name"] = vendorName, ["calculationFactor"] = 2.5 }, seed.VendorETag));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var locationName = Secret("Lagerort");
        var location = (await _api.Stock.CreateLocation(admin, locationName)).Id;
        var ean = ArticleApi.NewEan();
        secrets.Add(ean);
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed, Secret("Stumpenkerze"), ean);
        const string quantity = "7.125";
        const string valuation = "12.34";

        var run = await _api.CreateRun(location, InventoryApi.Today, admin);
        var scanned = await _api.Scan(admin, run.Id, Guid.CreateVersion7(), Spaced(ean));
        Assert.Equal(HttpStatusCode.Created, scanned.StatusCode);
        var counted = await admin.SendAsync(Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run.Id}/entries", EntryBody(Guid.CreateVersion7(), article, quantity, valuation)));
        Assert.Equal(HttpStatusCode.Created, counted.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _api.Create(admin, InventoryApi.Input(location, InventoryApi.Today))).StatusCode);

        var entries = provider.Entries.ToArray();
        Assert.Contains(entries, e => e.Category == LogCategory);
        Assert.All(entries, entry =>
        {
            var text = AllText(entry);
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, text);
            }

            Assert.DoesNotContain(quantity, text);
            Assert.DoesNotContain(valuation, text);
            Assert.DoesNotContain(AdminOid, text);
            Assert.DoesNotContain(AdminName, text);
        });
    }

    private static string Spaced(string ean) => $"{ean[..4]}-{ean[4..8]} {ean[8..]}";
}
