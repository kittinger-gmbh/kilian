using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// The auto mode of the count (US2, contracts/openapi.yaml <c>scanInventoryEntry</c> and <c>listInventoryEntries</c>, research R5): one
/// scan adds one piece with the article's default valuation, a repeated <c>entryId</c> is idempotent, an EAN is normalised and checked, a
/// closed run refuses scans, and the logs never carry an EAN or a name. The clock stands on <see cref="KilianFactory.FixedNow"/>.
/// </summary>
public sealed class ScanTests : IClassFixture<KilianFactory>
{
    private const string LogCategory = "Kilian.Api.Inventory";

    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public ScanTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private async Task<Guid> NewLocation(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    private async Task<Guid> SeedVendor(HttpClient admin) => (await _api.Stock.Articles.SeedMasterData(admin)).VendorId;

    /// <summary>An article of a fresh vendor with one EAN; returns its id, its name and the EAN.</summary>
    private async Task<(Guid Id, string Name, string Ean)> NewArticle(HttpClient admin, string? ean = null)
    {
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var code = ean ?? ArticleApi.NewEan();
        var (id, _, name) = await _api.Stock.CreateArticle(admin, seed, null, code);
        return (id, name, code);
    }

    /// <summary>The EAN with spaces and hyphens typed in, as a scanner or a person may send it.</summary>
    private static string Spaced(string ean) => $"{ean[..4]}-{ean[4..8]} {ean[8..]}";

    /// <summary>The same EAN with its last digit changed, so the check digit is wrong.</summary>
    private static string WrongCheckDigit(string ean) => ean[..^1] + ((ean[^1] - '0' + 1) % 10);

    private static string[] Errors(JsonElement problem, string field) => InventoryApi.Errors(problem, field);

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

    // ------------------------------------------------------------------ the scan

    [Fact]
    public async Task Scan_KnownEan_IsCreated_WithOneUnitAtTheBuyingPrice_AndStamps()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entryId = Guid.CreateVersion7();
        var now = _factory.Time.GetUtcNow();

        var response = await _api.Scan(admin, run.Id, entryId, Spaced(article.Ean));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.NotNull(response.Headers.ETag);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(entryId, body.GetProperty("id").GetGuid());
        Assert.Equal(1m, body.GetProperty("quantity").GetDecimal());
        Assert.Equal(3.98m, body.GetProperty("buyingPrice").GetDecimal());
        Assert.Equal(3.98m, body.GetProperty("valuation").GetDecimal());
        Assert.False(body.GetProperty("isValuationAdjusted").GetBoolean());
        Assert.Equal(0, body.GetProperty("revaluedCount").GetInt32());
        Assert.Equal(article.Id, body.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(article.Name, body.GetProperty("article").GetProperty("name").GetString());
        Assert.True(body.GetProperty("article").GetProperty("isActive").GetBoolean());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("vendor").GetProperty("name").GetString()));
        Assert.Equal(now, body.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("created").GetProperty("by").GetString()));
        Assert.Equal(now, body.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(response.Headers.ETag!.Tag, body.GetProperty("etag").GetString());
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Scan_UsesTheStoredValuation_WhenTheArticleHasOne()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        await _api.SetArticleValuation(article.Id, 2.5m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var body = await InventoryApi.ReadJson(await _api.Scan(admin, run.Id, Guid.CreateVersion7(), article.Ean));

        Assert.Equal(2.5m, body.GetProperty("valuation").GetDecimal());
        Assert.Equal(3.98m, body.GetProperty("buyingPrice").GetDecimal());
        Assert.False(body.GetProperty("isValuationAdjusted").GetBoolean());
    }

    [Fact]
    public async Task Scan_RepeatedEntryId_IsOk_WithTheStoredEntry_AndOneRow()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entryId = Guid.CreateVersion7();

        var first = await _api.Scan(admin, run.Id, entryId, article.Ean);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await InventoryApi.ReadJson(first);

        _factory.Time.Advance(TimeSpan.FromSeconds(5));
        var retry = await _api.Scan(admin, run.Id, entryId, article.Ean);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(first.Headers.ETag!.Tag, retry.Headers.ETag!.Tag);
        var retryBody = await InventoryApi.ReadJson(retry);
        Assert.Equal(entryId, retryBody.GetProperty("id").GetGuid());
        Assert.Equal(0, retryBody.GetProperty("revaluedCount").GetInt32());
        Assert.Equal(firstBody.GetProperty("created").GetProperty("at").GetDateTimeOffset(), retryBody.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Scan_EntryIdOfAnotherRun_IsBadRequest_InvalidEntryId()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var first = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var second = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entryId = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, first.Id, entryId, article.Ean)).StatusCode);

        var response = await _api.Scan(admin, second.Id, entryId, article.Ean);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidEntryId"], Errors(await InventoryApi.ReadJson(response), "entryId"));
        Assert.Equal(0, await _api.EntryCount(second.Id));
        Assert.Equal(1, await _api.EntryCount(first.Id));
    }

    [Fact]
    public async Task Scan_MissingOrMalformedFields_IsBadRequest_WithFieldCodes()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var notAGuid = await admin.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run.Id}/scans", new JsonObject
        {
            ["entryId"] = "not-a-guid",
            ["ean"] = "4006381333931",
        }));
        var withoutEan = await admin.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run.Id}/scans", new JsonObject
        {
            ["entryId"] = Guid.CreateVersion7().ToString(),
        }));
        var tooLong = await admin.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run.Id}/scans", new JsonObject
        {
            ["entryId"] = Guid.CreateVersion7().ToString(),
            ["ean"] = new string('1', 51),
        }));

        Assert.Equal(HttpStatusCode.BadRequest, notAGuid.StatusCode);
        Assert.Equal(["invalidEntryId"], Errors(await InventoryApi.ReadJson(notAGuid), "entryId"));
        Assert.Equal(HttpStatusCode.BadRequest, withoutEan.StatusCode);
        Assert.Equal(["required"], Errors(await InventoryApi.ReadJson(withoutEan), "ean"));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(["tooLong"], Errors(await InventoryApi.ReadJson(tooLong), "ean"));
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Scan_UnknownValidEan_IsUnprocessable_NoArticle_WithTheNormalisedEan()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var unknown = ArticleApi.NewEan();

        var response = await _api.Scan(admin, run.Id, Guid.CreateVersion7(), Spaced(unknown));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal("noArticle", InventoryApi.Code(problem));
        Assert.Equal(unknown, problem.GetProperty("ean").GetString());
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Scan_InvalidEan_IsUnprocessable_InvalidEan_WithTheInputAsSent()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var valid13 = ArticleApi.NewEan();
        var wrong8 = StockApi.Ean8("4006381")[..^1] + ((StockApi.Ean8("4006381")[^1] - '0' + 1) % 10);
        // A 12-digit UPC-A is checked as its EAN-13 form with a leading zero: 11 digits plus the check digit of "0" + the 11 digits.
        const string upc = "12345678901";
        var upcValid = upc + StockApi.CheckDigit("0" + upc);
        var upcWrong = upc + ((upcValid[^1] - '0' + 1) % 10);
        var inputs = new[] { WrongCheckDigit(valid13), wrong8, upcWrong, "abc-123", "12345", "4006 381 33393X" };

        foreach (var input in inputs)
        {
            var response = await _api.Scan(admin, run.Id, Guid.CreateVersion7(), input);
            Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity, $"'{input}' answered {(int)response.StatusCode}");
            var problem = await InventoryApi.ReadJson(response);
            Assert.Equal("invalidEan", InventoryApi.Code(problem));
            Assert.Equal(input, problem.GetProperty("input").GetString());
        }

        // Valid 8-digit and UPC-A codes pass the format rules: they are looked up and, being unknown, answer noArticle with the normalised EAN.
        var eight = StockApi.Ean8("4006381");
        var upcAsEan = await _api.Scan(admin, run.Id, Guid.CreateVersion7(), eight);
        Assert.Equal("noArticle", InventoryApi.Code(await InventoryApi.ReadJson(upcAsEan)));
        var upcLookup = await _api.Scan(admin, run.Id, Guid.CreateVersion7(), upcValid);
        var upcProblem = await InventoryApi.ReadJson(upcLookup);
        Assert.Equal("noArticle", InventoryApi.Code(upcProblem));
        Assert.Equal("0" + upcValid, upcProblem.GetProperty("ean").GetString());
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Scan_DeactivatedArticle_IsCreated_WithIsActiveFalse()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var etag = await ArticleEtag(admin, article.Id);
        var deactivated = await admin.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{article.Id}/active", etag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await _api.Scan(admin, run.Id, Guid.CreateVersion7(), article.Ean);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.False(body.GetProperty("article").GetProperty("isActive").GetBoolean());
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    private async Task<string> ArticleEtag(HttpClient admin, Guid articleId)
    {
        var response = await admin.GetAsync($"{ArticleApi.Url}/{articleId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    [Fact]
    public async Task Scan_IntoAClosedRun_IsConflict_NotOpen_ForAdmin_AndNotFound_ForUser()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var closed = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closed.Id, closed.ETag)).StatusCode);
        using var user = _api.As(Caller.User);

        var asAdmin = await _api.Scan(admin, closed.Id, Guid.CreateVersion7(), article.Ean);
        var asUser = await _api.Scan(user, closed.Id, Guid.CreateVersion7(), article.Ean);

        Assert.Equal(HttpStatusCode.Conflict, asAdmin.StatusCode);
        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(asAdmin)));
        Assert.Equal(HttpStatusCode.NotFound, asUser.StatusCode);
        Assert.Equal(0, await _api.EntryCount(closed.Id));
    }

    [Fact]
    public async Task Scan_IsAllowedForUsers_AndRefusedWithoutAuthenticationOrRole()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        using var user = _api.As(Caller.User);
        using var noRole = _api.As(Caller.NoRole);
        using var anonymous = _api.As(Caller.Anonymous);

        var asUser = await _api.Scan(user, run.Id, Guid.CreateVersion7(), article.Ean);
        var asNoRole = await _api.Scan(noRole, run.Id, Guid.CreateVersion7(), article.Ean);
        var asAnonymous = await _api.Scan(anonymous, run.Id, Guid.CreateVersion7(), article.Ean);

        Assert.Equal(HttpStatusCode.Created, asUser.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asNoRole.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Scan_ForUsers_OmitsTheActorName_ButAdminsSeeIt()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        using var user = _api.As(Caller.User);

        var asUser = await InventoryApi.ReadJson(await _api.Scan(user, run.Id, Guid.CreateVersion7(), article.Ean));
        var asAdmin = await InventoryApi.ReadJson(await _api.Scan(admin, run.Id, Guid.CreateVersion7(), article.Ean));

        Assert.False(asUser.GetProperty("created").TryGetProperty("by", out _));
        Assert.True(asAdmin.GetProperty("created").TryGetProperty("by", out _));
    }

    // ------------------------------------------------------------------ the list

    [Fact]
    public async Task List_PagesOf25_NewestFirst_WithTheMatchCount()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var scanned = new List<Guid>();
        for (var i = 0; i < 30; i++)
        {
            var entryId = Guid.CreateVersion7();
            _factory.Time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, run.Id, entryId, article.Ean)).StatusCode);
            scanned.Add(entryId);
        }

        var first = await InventoryApi.ReadJson(await _api.ListEntries(admin, run.Id));
        var second = await InventoryApi.ReadJson(await _api.ListEntries(admin, run.Id, 2));

        Assert.Equal(1, first.GetProperty("page").GetInt32());
        Assert.Equal(25, first.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, first.GetProperty("pageCount").GetInt32());
        Assert.Equal(30, first.GetProperty("matchCount").GetInt32());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(30, second.GetProperty("matchCount").GetInt32());

        var ids = first.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("id").GetGuid())
            .Concat(second.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()))
            .ToList();
        Assert.Equal(25, first.GetProperty("items").GetArrayLength());
        Assert.Equal(5, second.GetProperty("items").GetArrayLength());
        Assert.Equal(scanned.AsEnumerable().Reverse(), ids);
    }

    [Fact]
    public async Task List_ForUsers_OfAClosedRun_IsNotFound_AndOfAnOpenRunIsOk()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var open = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var closed = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closed.Id, closed.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, open.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);
        using var user = _api.As(Caller.User);

        var userOnClosed = await _api.ListEntries(user, closed.Id);
        var userOnOpen = await _api.ListEntries(user, open.Id);
        var adminOnClosed = await _api.ListEntries(admin, closed.Id);

        Assert.Equal(HttpStatusCode.NotFound, userOnClosed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, userOnOpen.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminOnClosed.StatusCode);
        Assert.Equal(0, (await InventoryApi.ReadJson(adminOnClosed)).GetProperty("matchCount").GetInt32());
    }

    // ------------------------------------------------------------------ logs

    [Fact]
    public async Task Scans_LogOneLinePerOutcome_AndNeverAnEanOrAName()
    {
        var provider = new CapturingProvider();
        using var capture = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var unknown = ArticleApi.NewEan();
        using var logged = capture.CreateClient();
        logged.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.Admin)));

        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(logged, run.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _api.Scan(logged, run.Id, Guid.CreateVersion7(), unknown)).StatusCode);

        var lines = provider.Entries.Where(e => e.Category == LogCategory).ToList();
        Assert.Contains(lines, e => AllText(e).Contains(run.Id.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(lines, e => AllText(e).Contains("noArticle", StringComparison.Ordinal));
        // Framework lines (EF, ASP.NET) are not ours to filter; the application's own categories must stay free of EANs and names.
        Assert.All(provider.Entries.Where(e => e.Category.StartsWith("Kilian.", StringComparison.Ordinal)), e =>
        {
            Assert.DoesNotContain(article.Ean, AllText(e), StringComparison.Ordinal);
            Assert.DoesNotContain(unknown, AllText(e), StringComparison.Ordinal);
            Assert.DoesNotContain(article.Name, AllText(e), StringComparison.Ordinal);
        });
    }
}
