using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// Principles III and IV for articles: the actor's id is never serialized in any response, and the structured logs carry ids, events,
/// <c>EanCount</c> and <c>Code</c> but no article, vendor or category names, EANs or the actor's id or name.
/// </summary>
public sealed class ArticlePrivacyAndLoggingTests : IClassFixture<KilianFactory>
{
    private const string ActorOid = "11111111-1111-1111-1111-111111111111";
    private const string UserOid = "22222222-2222-2222-2222-222222222222";
    private const string AdminName = "Test Person";
    private const string LogCategory = "Kilian.Api.Articles";

    private readonly KilianFactory _factory;

    public ArticlePrivacyAndLoggingTests(KilianFactory factory) => _factory = factory;

    private sealed record Line(string Category, LogLevel Level, string Text, Dictionary<string, string> Values);

    private sealed class CapturingProvider : ILoggerProvider
    {
        public ConcurrentQueue<Line> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Lines);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<Line> lines) : ILogger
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

                lines.Enqueue(new Line(category, logLevel, formatter(state, exception) + exception, values));
            }
        }
    }

    private static string AllText(Line line) => line.Text + " " + string.Join(' ', line.Values.Select(v => v.Key + "=" + v.Value));

    /// <summary>The request body of an article with the given EANs (valid defaults from <see cref="Body"/>).</summary>
    private static string ArticleJson(Seed seed, string? name = null, params string[] eans) =>
        Body(seed, name, new JsonObject { ["eans"] = JsonSerializer.SerializeToNode(eans) }).ToJsonString();

    private HttpClient Bearer(HttpClient client, TokenOptions options)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(options));
        return client;
    }

    [Fact]
    public async Task Responses_NeverContainActorId_ForAdminsOrUsers()
    {
        var api = new ArticleApi(_factory);
        using var admin = api.Admin();
        using var user = Bearer(_factory.CreateClient(), new TokenOptions { Oid = UserOid, Roles = ["User"] });
        var seed = await api.SeedMasterData(admin);
        var ean = NewEan();

        var adminCreate = await admin.SendAsync(Request(HttpMethod.Post, Url, null, ArticleJson(seed, null, ean)));
        Assert.Equal(HttpStatusCode.Created, adminCreate.StatusCode);
        var created = await ReadJson(adminCreate);
        var id = created.GetProperty("id").GetGuid();
        var bodies = new List<string> { created.GetRawText() };

        var userCreate = await user.SendAsync(Request(HttpMethod.Post, Url, null, ArticleJson(seed, null, NewEan())));
        Assert.Equal(HttpStatusCode.Created, userCreate.StatusCode);
        var userCreated = await ReadJson(userCreate);
        var userId = userCreated.GetProperty("id").GetGuid();
        bodies.Add(userCreated.GetRawText());

        var updated = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", adminCreate.Headers.ETag!.Tag, ArticleJson(seed, UniqueName(), ean)));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        bodies.Add(await updated.Content.ReadAsStringAsync());

        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", updated.Headers.ETag!.Tag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        bodies.Add(await off.Content.ReadAsStringAsync());

        foreach (var url in new[] { $"{Url}/{id}", Url, $"{Url}/{id}/history" })
        {
            bodies.Add(await admin.GetStringAsync(url));
        }

        foreach (var url in new[] { $"{Url}/{userId}", Url, $"{Url}/{userId}/history" })
        {
            bodies.Add(await user.GetStringAsync(url));
        }

        // Neither the admin's nor the user's id is serialized, and no history entry carries an actor id field.
        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain(ActorOid, body);
            Assert.DoesNotContain(UserOid, body);
            Assert.DoesNotContain("actorId", body, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Actions_LogOneLineEach_WithIdsEventsEanCountAndCode_ButNoNamesEansOrActor()
    {
        var provider = new CapturingProvider();
        using var capture = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        using var client = Bearer(capture.CreateClient(), TestJwt.For(Caller.Admin));

        var secrets = new List<string>();
        string Secret(string prefix)
        {
            var value = $"{prefix} {Guid.NewGuid():N}";
            secrets.Add(value);
            return value;
        }

        var vendorName = Secret("Lieferant");
        var parentName = Secret("Oberkategorie");
        var leafName = Secret("Unterkategorie");
        var nameA = Secret("Artikel");
        var renamedA = Secret("Umbenannt");
        var nameB = Secret("Doppelt");
        var nameC = Secret("Gelöscht");
        var ean1 = NewEan();
        var ean2 = NewEan();
        var ean3 = NewEan();
        var ean4 = NewEan();
        secrets.AddRange([ean1, ean2, ean3, ean4]);

        var vendor = await client.PostAsJsonAsync("/api/vendors", new { name = vendorName, calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, vendor.StatusCode);
        var vendorId = (await ReadJson(vendor)).GetProperty("id").GetGuid();

        var categories = new CategoryApi(_factory);
        var account = await categories.CreateAccount(client);
        var parent = await categories.CreateCategory(client, account.Id, null, parentName);
        var leaf = await categories.CreateCategory(client, account.Id, parent.Id, leafName);
        var seed = new Seed(vendorId, vendor.Headers.ETag!.Tag, account.Id, parent.Id, leaf.Id, leaf.ETag);

        // Created with two EANs (A), refused for an EAN of A (B), renamed with one EAN (A), refused for a non-leaf category (A),
        // deactivated and reactivated (A), created (C) and deleted (C).
        var createA = await client.SendAsync(Request(HttpMethod.Post, Url, null, ArticleJson(seed, nameA, ean1, ean2)));
        Assert.Equal(HttpStatusCode.Created, createA.StatusCode);
        var idA = (await ReadJson(createA)).GetProperty("id").GetGuid();

        var duplicate = await client.SendAsync(Request(HttpMethod.Post, Url, null, ArticleJson(seed, nameB, ean2)));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var renamed = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{idA}", createA.Headers.ETag!.Tag, ArticleJson(seed, renamedA, ean3)));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var notLeaf = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{idA}", renamed.Headers.ETag!.Tag, ArticleJson(seed with { CategoryId = parent.Id }, renamedA, ean3)));
        Assert.Equal(HttpStatusCode.Conflict, notLeaf.StatusCode);

        var off = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{idA}/active", renamed.Headers.ETag!.Tag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var on = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{idA}/active", off.Headers.ETag!.Tag, "{\"isActive\":true}"));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);

        var createC = await client.SendAsync(Request(HttpMethod.Post, Url, null, ArticleJson(seed, nameC, ean4)));
        Assert.Equal(HttpStatusCode.Created, createC.StatusCode);
        var idC = (await ReadJson(createC)).GetProperty("id").GetGuid();
        var deleted = await client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{idC}", createC.Headers.ETag!.Tag));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var lines = provider.Lines.ToArray();
        var articleLines = lines.Where(l => l.Category == LogCategory).ToArray();

        // Six actions and two refusals, each exactly one Information line.
        Assert.Equal(8, articleLines.Length);
        Assert.All(articleLines, line => Assert.Equal(LogLevel.Information, line.Level));

        var actions = new (string Event, Guid Id, string? EanCount)[]
        {
            ("Created", idA, "2"),
            ("Changed", idA, "1"),
            ("Deactivated", idA, null),
            ("Reactivated", idA, null),
            ("Created", idC, "1"),
            ("Deleted", idC, null),
        };
        foreach (var (historyEvent, id, eanCount) in actions)
        {
            var matches = articleLines.Where(l => !l.Values.ContainsKey("Code")
                && l.Values.GetValueOrDefault("Id") == id.ToString()
                && l.Values.GetValueOrDefault("Event") == historyEvent).ToArray();
            Assert.True(matches.Length == 1, $"{historyEvent} {id}: {matches.Length} log lines");
            if (eanCount is not null)
            {
                Assert.Equal(eanCount, matches[0].Values.GetValueOrDefault("EanCount"));
            }
        }

        // Refusals log the machine-readable code only: the EAN that is taken and the category that is not a leaf stay out of the log.
        Assert.Single(articleLines, l => l.Values.GetValueOrDefault("Code") == "eanAssigned" && l.Values.GetValueOrDefault("Event") == "Created");
        Assert.Single(articleLines, l => l.Values.GetValueOrDefault("Code") == "categoryId:notLeaf" && l.Values.GetValueOrDefault("Event") == "Changed");

        Assert.All(lines, line =>
        {
            var text = AllText(line);
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, text);
            }

            Assert.DoesNotContain(ActorOid, text);
            Assert.DoesNotContain(AdminName, text);
        });
    }
}
