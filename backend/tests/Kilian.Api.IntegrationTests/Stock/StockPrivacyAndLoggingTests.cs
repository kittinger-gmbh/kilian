using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Principles III and IV for stock movements (plan "Constitution check"): the actors' ids are never serialized, and the structured logs
/// carry one line per action (<c>StockMovement {Id} {Number} {Event} {Type} {LineCount}</c>), one line per refusal with its <c>Code</c>,
/// and no names, EANs or quantities of articles.
/// </summary>
public sealed class StockPrivacyAndLoggingTests : IClassFixture<KilianFactory>
{
    private const string LogCategory = "Kilian.Api.Stock";
    private const string AdminOid = UserOid; // the default token of Admin and User (StockApi)
    private const string OtherOid = "22222222-2222-2222-2222-222222222222";
    private const string AdminName = "Test Person";

    private readonly KilianFactory _factory;
    private readonly StockApi _api;

    public StockPrivacyAndLoggingTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new StockApi(factory);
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

    private static string AllText(LogEntry entry) => entry.Text + " " + string.Join(' ', entry.Values.Select(v => v.Key + "=" + v.Value));

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private HttpClient Bearer(HttpClient client, TokenOptions options)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(options));
        return client;
    }

    [Fact]
    public async Task Responses_NeverCarryAnActorId_ForAdminsOrUsers()
    {
        using var admin = _api.Admin();
        using var user = _api.OtherUser(OtherOid);
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        var bodies = new List<string>();

        var adminDraft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var userDraft = await _api.CreateDraft(user, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, adminDraft.Id, adminDraft.ETag, Delivery(seed.VendorId, [location], Line(Guid.CreateVersion7(), article, (location, "4"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        bodies.Add(await saved.Content.ReadAsStringAsync());
        var finalized = await _api.Finalize(admin, adminDraft.Id, saved.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);
        bodies.Add(await finalized.Content.ReadAsStringAsync());
        var reverted = await admin.PostAsync($"{MovementsUrl}/{adminDraft.Id}/revert", null);
        Assert.Equal(HttpStatusCode.Created, reverted.StatusCode);
        bodies.Add(await reverted.Content.ReadAsStringAsync());

        foreach (var (client, id) in new[] { (admin, adminDraft.Id), (user, userDraft.Id) })
        {
            bodies.Add(await client.GetStringAsync($"{MovementsUrl}/{id}"));
            bodies.Add(await client.GetStringAsync($"{MovementsUrl}/{id}/history"));
        }

        bodies.Add(await admin.GetStringAsync(MovementsUrl));
        bodies.Add(await user.GetStringAsync(MovementsUrl));
        bodies.Add(await admin.GetStringAsync($"{MovementsUrl}/open-count"));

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
    public async Task EveryAction_LogsOneLine_WithIdNumberEventTypeAndLineCount_AndEveryRefusalItsCode()
    {
        var provider = new CapturingProvider();
        using var capture = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        using var admin = Bearer(capture.CreateClient(), TestJwt.For(Caller.Admin));
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (first, _, _, _) = await _api.CreateArticle(admin, seed);
        var (second, _, _, _) = await _api.CreateArticle(admin, seed);

        // Created empty, changed to two lines, finalized; created empty and deleted; reverted; refused several times.
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(
            seed.VendorId,
            [location],
            Line(Guid.CreateVersion7(), first, (location, "2")),
            Line(Guid.CreateVersion7(), second, (location, "3"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag)).StatusCode);
        var revertId = (await ReadJson(await admin.PostAsync($"{MovementsUrl}/{draft.Id}/revert", null))).GetProperty("id").GetGuid();

        var empty = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Discard(admin, empty.Id, empty.ETag)).StatusCode);

        var noLines = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        Assert.Equal(HttpStatusCode.Conflict, (await _api.Finalize(admin, noLines.Id, noLines.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"{MovementsUrl}/{noLines.Id}/revert", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"{MovementsUrl}/{draft.Id}/revert", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _api.Create(admin, Delivery(Guid.NewGuid(), [location]))).StatusCode);

        var entries = provider.Entries.Where(e => e.Category == LogCategory).ToArray();
        Assert.All(entries, entry => Assert.StartsWith("StockMovement", entry.Text));

        // One Information line per action, with the id, the stored number, the event, the type and the line count.
        var actions = new (Guid Id, string Event, string Type, int LineCount)[]
        {
            (draft.Id, "Created", "Delivery", 0),
            (draft.Id, "Changed", "Delivery", 2),
            (draft.Id, "Finalized", "Delivery", 2),
            (revertId, "Created", "Correction", 2),
            (empty.Id, "Created", "Delivery", 0),
            (empty.Id, "Deleted", "Delivery", 0),
        };
        foreach (var action in actions)
        {
            var matches = entries.Where(e => e.Values.GetValueOrDefault("Id") == action.Id.ToString()
                && e.Values.GetValueOrDefault("Event") == action.Event
                && !e.Values.ContainsKey("Code")).ToArray();
            Assert.True(matches.Length == 1, $"{action.Event} {action.Id}: {matches.Length} lines");
            var values = matches[0].Values;
            Assert.True(int.TryParse(values.GetValueOrDefault("Number"), out var number) && number > 0, $"{action.Event}: no number");
            Assert.Equal(action.Type, values.GetValueOrDefault("Type"));
            Assert.Equal(action.LineCount.ToString(), values.GetValueOrDefault("LineCount"));
        }

        // Refusals carry the code and the movement id where there is one.
        var refusals = new (Guid? Id, string Event, string Code)[]
        {
            (noLines.Id, "Finalized", "noLines"),
            (noLines.Id, "Created", "notFinalized"),
            (draft.Id, "Created", "alreadyReverted"),
            (null, "Created", "vendorId:notFound"),
        };
        foreach (var refusal in refusals)
        {
            var matches = entries.Where(e => e.Values.GetValueOrDefault("Code") == refusal.Code
                && e.Values.GetValueOrDefault("Event") == refusal.Event
                && (refusal.Id is null
                    ? !e.Values.ContainsKey("Id")
                    : e.Values.GetValueOrDefault("Id") == refusal.Id.Value.ToString())).ToArray();
            Assert.True(matches.Length == 1, $"{refusal.Event} {refusal.Code}: {matches.Length} lines");
        }
    }

    [Fact]
    public async Task NoLine_CarriesVendorLocationArticleNameEanOrQuantity_NorAnyActorNameOrId()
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

        var seed = await _api.Articles.SeedMasterData(admin);
        var vendorName = Secret("Lieferant");
        var renamed = await admin.SendAsync(Json(HttpMethod.Put, $"/api/vendors/{seed.VendorId}", new JsonObject { ["name"] = vendorName, ["calculationFactor"] = 2.5 }, seed.VendorETag));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var (location, _) = await _api.CreateLocation(admin, Secret("Lagerort"));
        var ean = ArticleApi.NewEan();
        secrets.Add(ean);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, Secret("Stumpenkerze"), ean);
        const string quantity = "7.125";

        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.CreateVersion7(), article, (location, quantity))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag)).StatusCode);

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
            Assert.DoesNotContain(AdminOid, text);
            Assert.DoesNotContain(AdminName, text);
        });
    }
}
