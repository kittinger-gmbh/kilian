using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>
/// Principles III and IV for tax rates, proceeds accounts and categories: the actor's id is never serialized, Users get no
/// <c>by</c>, and the structured logs carry ids, events, <c>CascadeCount</c> and <c>Code</c> but no names or personal data.
/// </summary>
public sealed class NewKindsPrivacyAndLoggingTests : IClassFixture<KilianFactory>
{
    private const string ActorOid = "11111111-1111-1111-1111-111111111111";
    private const string AdminName = "Test Person";

    /// <summary>
    /// The percentage as a number of its own, not as digits of a longer one: the request duration "112.3456ms" holds "12.34" by chance.
    /// </summary>
    private static readonly Regex LeakedPercentage = new(@"(?<![0-9]|[0-9][.,:])12[.,]340*(?![0-9]|ms)", RegexOptions.CultureInvariant);

    private readonly KilianFactory _factory;

    public NewKindsPrivacyAndLoggingTests(KilianFactory factory) => _factory = factory;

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

    [Fact]
    public async Task WriteResponsesListsDetailsAndHistory_NeverContainActorIdOrName_ForUsersAndNeverTheId()
    {
        var api = new CategoryApi(_factory);
        using var admin = api.Admin();
        using var user = _factory.CreateClientAs(Caller.User);
        var account = await api.CreateAccount(admin);
        var parent = await api.CreateCategory(admin, account.Id);
        var sub = await api.CreateCategory(admin, account.Id, parent.Id);
        var rateId = (await ReadJson(await admin.GetAsync($"{AccountsUrl}/{account.Id}"))).GetProperty("taxRate").GetProperty("id").GetGuid();

        var write = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{parent.Id}/active", await ListETag(admin, parent.Id), "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, write.StatusCode);
        var bodies = new List<string> { await write.Content.ReadAsStringAsync() };
        foreach (var url in new[]
        {
            "/api/tax-rates", $"/api/tax-rates/{rateId}", $"/api/tax-rates/{rateId}/history",
            AccountsUrl, $"{AccountsUrl}/{account.Id}", $"{AccountsUrl}/{account.Id}/history",
            Url, $"{Url}/{parent.Id}", $"{Url}/{sub.Id}", $"{Url}/{parent.Id}/history", $"{Url}/{sub.Id}/history",
        })
        {
            bodies.Add(await admin.GetStringAsync(url));
        }

        // Admins see actor names, but never ids; the history never carries an actor id field.
        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain(ActorOid, body);
            Assert.DoesNotContain("actorId", body, StringComparison.OrdinalIgnoreCase);
        });

        // Users get no actor name anywhere, and no `by` in any details view.
        foreach (var url in new[] { $"/api/tax-rates/{rateId}", $"{AccountsUrl}/{account.Id}", $"{Url}/{parent.Id}", $"{Url}/{sub.Id}" })
        {
            var json = await ReadJson(await user.GetAsync(url));
            Assert.False(json.GetProperty("created").TryGetProperty("by", out _), url);
            Assert.False(json.GetProperty("lastChanged").TryGetProperty("by", out _), url);
            Assert.DoesNotContain(AdminName, json.GetRawText());
            Assert.DoesNotContain(ActorOid, json.GetRawText());
        }

        foreach (var url in new[] { "/api/tax-rates", AccountsUrl, Url })
        {
            var body = await user.GetStringAsync(url);
            Assert.DoesNotContain(AdminName, body);
            Assert.DoesNotContain(ActorOid, body);
        }
    }

    [Theory]
    [InlineData("TaxRate 12.34 saved", true)]
    [InlineData("Percentage=12,34", true)]
    [InlineData("rate 12.3400.", true)]
    [InlineData("Request finished HTTP/1.1 GET - 200 112.3456ms", false)]
    [InlineData("Request finished HTTP/1.1 GET - 200 12.3456ms", false)]
    [InlineData("Request finished HTTP/1.1 GET - 200 12.34ms", false)]
    [InlineData("at 10:15:12.3400000", false)]
    public void ThePercentageMatch_FindsALeak_AndIgnoresChanceDigits(string text, bool leak) => Assert.Equal(leak, LeakedPercentage.IsMatch(text));

    [Fact]
    public async Task Actions_LogOneLineEach_WithIdsEventsCascadeCountAndCode_ButNoNamesOrActor()
    {
        var provider = new CapturingProvider();
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.Admin)));

        var secrets = new List<string>();
        string Secret(string prefix)
        {
            var value = $"{prefix}Geheim{Guid.NewGuid():N}";
            secrets.Add(value);
            return value;
        }

        var accountName = Secret("Konto");
        var parentName = Secret("Eltern");
        var subName = Secret("Kind");
        var renamed = Secret("Neu");
        var percentage = 12.34m;

        var rate = await client.PostAsJsonAsync("/api/tax-rates", new { percentage });
        Assert.Equal(HttpStatusCode.Created, rate.StatusCode);
        var rateId = (await ReadJson(rate)).GetProperty("id").GetGuid();
        var rateOff = await client.SendAsync(Request(HttpMethod.Put, $"/api/tax-rates/{rateId}/active", rate.Headers.ETag!.Tag, "{\"isActive\":false}"));
        var rateOn = await client.SendAsync(Request(HttpMethod.Put, $"/api/tax-rates/{rateId}/active", rateOff.Headers.ETag!.Tag, "{\"isActive\":true}"));
        Assert.Equal(HttpStatusCode.OK, rateOn.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/tax-rates", new { percentage })).StatusCode);

        var account = await client.PostAsJsonAsync(AccountsUrl, new { accountNumber = 4991, name = accountName, taxRateId = rateId });
        Assert.Equal(HttpStatusCode.Created, account.StatusCode);
        var accountId = (await ReadJson(account)).GetProperty("id").GetGuid();
        var renamedAccount = await client.SendAsync(Request(HttpMethod.Put, $"{AccountsUrl}/{accountId}", account.Headers.ETag!.Tag, JsonSerializer.Serialize(new { name = renamed })));
        Assert.Equal(HttpStatusCode.OK, renamedAccount.StatusCode);
        var rateInUse = await client.SendAsync(Request(HttpMethod.Delete, $"/api/tax-rates/{rateId}", rateOn.Headers.ETag!.Tag));
        Assert.Equal(HttpStatusCode.Conflict, rateInUse.StatusCode);

        var parent = await Post(client, parentName, accountId);
        Assert.Equal(HttpStatusCode.Created, parent.StatusCode);
        var parentId = (await ReadJson(parent)).GetProperty("id").GetGuid();
        var sub = await Post(client, subName, accountId, parentId);
        Assert.Equal(HttpStatusCode.Created, sub.StatusCode);
        var subId = (await ReadJson(sub)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(client, parentName, accountId)).StatusCode); // duplicate

        var parentInUse = await client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{parentId}", await ListETag(client, parentId)));
        Assert.Equal(HttpStatusCode.Conflict, parentInUse.StatusCode);
        var off = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{parentId}/active", await ListETag(client, parentId), "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var on = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{parentId}/active", await ListETag(client, parentId), "{\"isActive\":true}"));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var rename = await Put(client, subId, renamed + "x", accountId, await ListETag(client, subId));
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, subId, await ListETag(client, subId))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, parentId, await ListETag(client, parentId))).StatusCode);

        var accountOff = await client.SendAsync(Request(HttpMethod.Put, $"{AccountsUrl}/{accountId}/active", await ListAccountETag(client, accountId), "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, accountOff.StatusCode);
        var accountDelete = await client.SendAsync(Request(HttpMethod.Delete, $"{AccountsUrl}/{accountId}", accountOff.Headers.ETag!.Tag));
        Assert.Equal(HttpStatusCode.NoContent, accountDelete.StatusCode);

        var all = provider.Lines.ToArray();
        Assert.NotEmpty(all);
        Assert.All(all, line =>
        {
            var text = AllText(line);
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, text);
            }

            Assert.DoesNotContain(ActorOid, text);
            Assert.DoesNotContain(AdminName, text);
            Assert.DoesNotMatch(LeakedPercentage, text);
        });

        var actions = all.Where(l => l.Level == LogLevel.Information
            && l.Category is "Kilian.Api.TaxRates" or "Kilian.Api.ProceedsAccounts" or "Kilian.Api.Categories").ToArray();

        var expected = new[]
        {
            ("Kilian.Api.TaxRates", "TaxRate", rateId, "Created"),
            ("Kilian.Api.TaxRates", "TaxRate", rateId, "Deactivated"),
            ("Kilian.Api.TaxRates", "TaxRate", rateId, "Reactivated"),
            ("Kilian.Api.ProceedsAccounts", "ProceedsAccount", accountId, "Created"),
            ("Kilian.Api.ProceedsAccounts", "ProceedsAccount", accountId, "Changed"),
            ("Kilian.Api.Categories", "Category", parentId, "Created"),
            ("Kilian.Api.Categories", "Category", subId, "Created"),
            ("Kilian.Api.Categories", "Category", parentId, "Deactivated"),
            ("Kilian.Api.Categories", "Category", parentId, "Reactivated"),
            ("Kilian.Api.Categories", "Category", subId, "Changed"),
            ("Kilian.Api.Categories", "Category", subId, "Deleted"),
            ("Kilian.Api.Categories", "Category", parentId, "Deleted"),
            ("Kilian.Api.ProceedsAccounts", "ProceedsAccount", accountId, "Deactivated"),
            ("Kilian.Api.ProceedsAccounts", "ProceedsAccount", accountId, "Deleted"),
        };
        foreach (var (category, kind, id, historyEvent) in expected)
        {
            var matches = actions.Where(l => l.Category == category
                && l.Values.GetValueOrDefault("Id") == id.ToString()
                && l.Values.GetValueOrDefault("Event") == historyEvent
                && !l.Values.ContainsKey("Code")
                && l.Text.StartsWith(kind + " ")).ToArray();
            Assert.True(matches.Length == 1, $"{kind} {id} {historyEvent}: {matches.Length} log lines");
        }

        // The cascade logs the number of additionally changed categories; the reactivation of a parent changes only itself.
        Assert.Equal("1", actions.Single(l => l.Values.GetValueOrDefault("Id") == parentId.ToString() && l.Values.GetValueOrDefault("Event") == "Deactivated").Values["CascadeCount"]);
        Assert.Equal("0", actions.Single(l => l.Values.GetValueOrDefault("Id") == parentId.ToString() && l.Values.GetValueOrDefault("Event") == "Reactivated").Values["CascadeCount"]);

        // Refusals log the machine-readable code, not the input.
        Assert.Contains(actions, l => l.Category == "Kilian.Api.TaxRates" && l.Values.GetValueOrDefault("Code") == "duplicate");
        Assert.Contains(actions, l => l.Category == "Kilian.Api.TaxRates" && l.Values.GetValueOrDefault("Code") == "inUse" && l.Values.GetValueOrDefault("Id") == rateId.ToString());
        Assert.Contains(actions, l => l.Category == "Kilian.Api.Categories" && l.Values.GetValueOrDefault("Code") == "inUse" && l.Values.GetValueOrDefault("Id") == parentId.ToString());
        Assert.Contains(actions, l => l.Category == "Kilian.Api.Categories" && (l.Values.GetValueOrDefault("Code") ?? "").StartsWith("name:duplicate"));
    }

    private static async Task<string> ListAccountETag(HttpClient client, Guid id)
    {
        var list = await ReadJson(await client.GetAsync(AccountsUrl));
        return list.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id).GetProperty("etag").GetString()!;
    }
}
