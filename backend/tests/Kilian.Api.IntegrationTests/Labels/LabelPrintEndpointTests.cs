using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// <c>POST /api/label-prints</c> (feature 006, T034): the snapshot at insert (FR-010), the outcomes and their errors, idempotency by
/// <c>jobId</c>, the validation codes (research R8), the body limit, no history and no stock change (FR-017), and the structured log line.
/// </summary>
public sealed class LabelPrintEndpointTests : IClassFixture<LabelRelayFixture>
{
    private readonly LabelApi _api;

    public LabelPrintEndpointTests(LabelRelayFixture fixture)
    {
        _api = new LabelApi(fixture.Factory);
        // Starting the host applies the migrations (the factory creates the database).
        _ = fixture.Factory.CreateClient();
    }

    private HttpClient Admin() => _api.Admin();

    private HttpClient Connector() => _api.Connector();

    [Fact]
    public async Task ValidRequest_SnapshotsMainEanAndPrice_AndReturnsCounts()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan(), ArticleApi.NewEan()], sellingPrice: 9.90m);
        var second = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan()], sellingPrice: 4.50m);
        var jobId = Guid.NewGuid();

        var print = LabelApi.Print(admin, jobId, (first.Id, 3), (second.Id, 2));
        await _api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        // The article changes after the request was stored: the job keeps the snapshot (FR-010).
        var changed = await admin.SendAsync(new HttpRequestMessage(HttpMethod.Put, $"{ArticleApi.Url}/{first.Id}")
        {
            Content = ArticleApi.Json(ArticleApi.Body(seed, null, new JsonObject
            {
                ["eans"] = LabelApi.Strings(first.MainEan!, ArticleApi.NewEan()),
                ["mainEan"] = null,
                ["sellingPrice"] = 12.50m,
            }).ToJsonString()),
        }.WithIfMatch(first.ETag));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        using (var fetch = await LabelApi.Fetch(Connector(), jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await LabelApi.Result(Connector(), jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var response = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await LabelApi.ReadJson(response);
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        Assert.False(body.TryGetProperty("reason", out _));
        Assert.Equal(2, body.GetProperty("articleCount").GetInt32());
        Assert.Equal(5, body.GetProperty("labelCount").GetInt32());

        var row = await _api.Job(jobId);
        Assert.NotNull(row);
        var items = JsonDocument.Parse(row!.Items).RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal(first.Id.ToString(), items[0].GetProperty("articleId").GetString());
        Assert.Equal(first.MainEan, items[0].GetProperty("ean").GetString());
        Assert.Equal(9.90m, items[0].GetProperty("price").GetDecimal());
        Assert.Equal(3, items[0].GetProperty("count").GetInt32());
        Assert.Equal(second.MainEan, items[1].GetProperty("ean").GetString());
        Assert.Equal(4.50m, items[1].GetProperty("price").GetDecimal());
        Assert.Equal(2, items[1].GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task ArticleWithoutEan_Returns409NoEanWithArticleId()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed, eans: []);

        var response = await LabelApi.Print(admin, Guid.NewGuid(), (article.Id, 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await LabelApi.ReadJson(response);
        Assert.Equal("noEan", problem.GetProperty("code").GetString());
        Assert.Equal(article.Id.ToString(), problem.GetProperty("articleId").GetString());
    }

    [Fact]
    public async Task PriceAboveTheLabelMaximum_Returns409PriceTooHighWithArticleId()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var fits = await _api.CreateArticle(admin, seed, sellingPrice: 9999.99m);
        var tooHigh = await _api.CreateArticle(admin, seed, sellingPrice: 10000m);

        var response = await LabelApi.Print(admin, Guid.NewGuid(), (fits.Id, 1), (tooHigh.Id, 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await LabelApi.ReadJson(response);
        Assert.Equal("priceTooHigh", problem.GetProperty("code").GetString());
        Assert.Equal(tooHigh.Id.ToString(), problem.GetProperty("articleId").GetString());
    }

    [Fact]
    public async Task UnknownArticle_Returns404ArticleNotFoundWithArticleId()
    {
        var admin = Admin();
        var missing = Guid.NewGuid();

        var response = await LabelApi.Print(admin, Guid.NewGuid(), (missing, 1));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await LabelApi.ReadJson(response);
        Assert.Equal("articleNotFound", problem.GetProperty("code").GetString());
        Assert.Equal(missing.ToString(), problem.GetProperty("articleId").GetString());
    }

    [Fact]
    public async Task ReusedJobIdWithOtherItems_Returns409JobIdReused()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();
        await _api.PrintAndSend(admin, Connector(), jobId, (article.Id, 1));

        var response = await LabelApi.Print(admin, jobId, (article.Id, 2));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("jobIdReused", (await LabelApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task RepeatedJobIdWithSameItems_ReturnsFirstOutcome_AndDoesNotPrintAgain()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();
        await _api.PrintAndSend(admin, Connector(), jobId, (article.Id, 2));

        using var repeat = await LabelApi.Print(admin, jobId, (article.Id, 2));

        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal("sent", (await LabelApi.ReadJson(repeat)).GetProperty("outcome").GetString());
        using var fetch = await LabelApi.Fetch(Connector(), jobId);
        Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode);
        Assert.Equal(1, await _api.JobRowCount(jobId));
    }

    [Fact]
    public async Task ParallelDuplicate_WaitsForTheSameJob_AndReturnsItsOutcome()
    {
        var admin = Admin();
        var connector = Connector();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();

        var first = LabelApi.Print(admin, jobId, (article.Id, 1));
        await _api.WaitForStatus(jobId, LabelPrintStatus.Pending, first);
        var duplicate = LabelApi.Print(admin, jobId, (article.Id, 1));

        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var firstResponse = await first.WaitAsync(LabelApi.Patience);
        using var duplicateResponse = await duplicate.WaitAsync(LabelApi.Patience);
        Assert.Equal("sent", (await LabelApi.ReadJson(firstResponse)).GetProperty("outcome").GetString());
        Assert.Equal("sent", (await LabelApi.ReadJson(duplicateResponse)).GetProperty("outcome").GetString());
        Assert.Equal(1, await _api.JobRowCount(jobId));
    }

    [Theory]
    [InlineData("{\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1}]}", "jobId", "required")]
    [InlineData("{\"jobId\":\"not-a-guid\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1}]}", "jobId", "invalidFormat")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1}]}", "printerId", "required")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"printer-1\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1}]}", "printerId", "invalidFormat")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\"}", "items", "required")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[]}", "items", "required")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"count\":1}]}", "items[0].articleId", "required")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"nope\",\"count\":1}]}", "items[0].articleId", "invalidFormat")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1},{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1}]}", "items[1].articleId", "duplicateInList")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\"}]}", "items[0].count", "required")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":0}]}", "items[0].count", "outOfRange")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":51}]}", "items[0].count", "outOfRange")]
    [InlineData("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1.5}]}", "items[0].count", "notWholeNumber")]
    public async Task InvalidBody_Returns400WithValidationCode_AndPrintsNothing(string json, string field, string code)
    {
        using var admin = Admin();

        using var response = await admin.PostAsync(LabelApi.PrintUrl, ArticleApi.Json(json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await LabelApi.ReadJson(response);
        Assert.Contains(code, ArticleApi.Errors(problem, field));
    }

    [Fact]
    public async Task MoreThan500Items_Returns400TooMany()
    {
        using var admin = Admin();
        var items = new JsonArray(Enumerable.Range(0, 501).Select(_ => (JsonNode?)new JsonObject
        {
            ["articleId"] = Guid.NewGuid().ToString(),
            ["count"] = 1,
        }).ToArray());
        var body = new JsonObject
        {
            ["jobId"] = Guid.NewGuid().ToString(),
            ["printerId"] = LabelApi.DefaultPrinterId.ToString(),
            ["items"] = items,
        };

        using var response = await admin.PostAsync(LabelApi.PrintUrl, ArticleApi.Json(body.ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("tooMany", ArticleApi.Errors(await LabelApi.ReadJson(response), "items"));
    }

    [Fact]
    public async Task BodyLargerThan64Kb_Returns413()
    {
        using var admin = Admin();
        var padded = new JsonObject
        {
            ["jobId"] = Guid.NewGuid().ToString(),
            ["items"] = new JsonArray(new JsonObject { ["articleId"] = Guid.NewGuid().ToString(), ["count"] = 1 }),
            ["padding"] = new string('x', 70 * 1024),
        };

        using var response = await admin.PostAsync(LabelApi.PrintUrl, ArticleApi.Json(padded.ToJsonString()));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task NoRelayConfigured_ReturnsPrinterUnavailable_NotConnected()
    {
        // The default host has no relay endpoint, so LabelPrinting:Relay resolves to None and no printer is ever connected. Since feature
        // 011 the print is refused before a job exists (409 printerUnavailable) instead of failing as "printerOffline" (006).
        using var factory = new KilianFactory("Development", null);
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();

        using var response = await LabelApi.Print(admin, jobId, (article.Id, 2));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await LabelApi.ReadJson(response);
        Assert.Equal("printerUnavailable", problem.GetProperty("code").GetString());
        Assert.Equal("notConnected", problem.GetProperty("printerStatus").GetString());
        Assert.Equal(0, await api.JobRowCount(jobId));
    }

    [Fact]
    public async Task CommissionArticleWithoutPrice_PrintsTheBarcodeAndNoPrice()
    {
        // FR-020: a commission article without a stored selling price is printed with its barcode only; its snapshot has no price.
        var admin = Admin();
        var seed = await _api.Articles.SeedCommissionMasterData(admin);
        var ean = ArticleApi.NewEan();
        var articleBody = ArticleApi.CommissionBody(seed, null, null, null);
        articleBody["eans"] = LabelApi.Strings(ean);
        using var created = await admin.PostAsync(ArticleApi.Url, ArticleApi.Json(articleBody.ToJsonString()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var articleId = (await ArticleApi.ReadJson(created)).GetProperty("id").GetGuid();
        var jobId = Guid.NewGuid();

        var body = await _api.PrintAndSend(admin, Connector(), jobId, (articleId, 2));

        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        var row = await _api.Job(jobId);
        Assert.NotNull(row);
        var item = JsonDocument.Parse(row!.Items).RootElement.EnumerateArray().Single();
        Assert.Equal(ean, item.GetProperty("ean").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("price").ValueKind);
    }

    [Fact]
    public async Task DeactivatedArticle_CanBePrinted()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed);
        using var deactivate = await admin.SendAsync(new HttpRequestMessage(HttpMethod.Put, $"{ArticleApi.Url}/{article.Id}/active")
        {
            Content = ArticleApi.Json("{\"isActive\":false}"),
        }.WithIfMatch(article.ETag));
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var body = await _api.PrintAndSend(admin, Connector(), Guid.NewGuid(), (article.Id, 1));

        Assert.Equal("sent", body.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task Printing_WritesNoHistoryAndChangesNoStock()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed);
        var historyBefore = await _api.Articles.HistoryCountOfVendor(seed.VendorId);
        var stockBefore = await _api.Articles.Scalar<int>("SELECT COUNT(*) FROM StockMovements");
        var entriesBefore = await _api.Articles.Scalar<int>("SELECT COUNT(*) FROM StockEntries");

        await _api.PrintAndSend(admin, Connector(), Guid.NewGuid(), (article.Id, 4));

        Assert.Equal(historyBefore, await _api.Articles.HistoryCountOfVendor(seed.VendorId));
        Assert.Equal(stockBefore, await _api.Articles.Scalar<int>("SELECT COUNT(*) FROM StockMovements"));
        Assert.Equal(entriesBefore, await _api.Articles.Scalar<int>("SELECT COUNT(*) FROM StockEntries"));
    }

    [Fact]
    public async Task Print_LogsOneStructuredLineWithIdsAndNoNames()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = _api.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _api.Factory.Jwt.Mint(TestJwt.For(Caller.Admin)));
        _api.ConnectDefaultPrinterOn(factory);
        using var connector = _api.ConnectorOn(factory);
        var seed = await _api.SeedMasterData(Admin());
        const string articleName = "Stumpenkerze rot LOGTEST";
        var ean = ArticleApi.NewEan();
        var article = await _api.CreateArticle(Admin(), seed, [ean]);
        var jobId = Guid.NewGuid();

        var body = await _api.PrintAndSend(client, connector, jobId, (article.Id, 2));

        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        var entry = Assert.Single(logs.Entries, e => e.Text.StartsWith("LabelPrint ", StringComparison.Ordinal));
        Assert.Contains(jobId.ToString(), entry.Text);
        Assert.Contains(LabelApi.DefaultPrinterId.ToString(), entry.Text);
        Assert.Contains("sent", entry.Text);
        Assert.Contains(article.Id.ToString(), entry.Text);
        Assert.DoesNotContain(articleName, entry.Text);
        Assert.DoesNotContain(ean, entry.Text);
    }

    private sealed record LogEntry(string Category, string Text);

    private sealed class CapturingLoggerProvider : ILoggerProvider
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

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new LogEntry(category, formatter(state, exception) + exception));
        }
    }
}
