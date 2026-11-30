using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// Shared helpers of the label printing tests (feature 006): article seeding through the API, the user calls
/// (<c>POST /api/label-prints</c>), the connector calls (negotiate, fetch, result), and the job rows read from the database.
/// The connector is played by the test itself with a connector token; the relay is the test relay (<c>LabelPrinting:Relay=Test</c>).
/// </summary>
internal sealed class LabelApi(KilianFactory factory)
{
    public const string PrintUrl = "/api/label-prints";
    public const string NegotiateUrl = "/api/printer-connector/negotiate";

    /// <summary>How long a test waits for a background print request before it fails (real time, not the fake clock).</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The printer every print of these tests names (feature 011): a seeded default printer with a certificate, connected whenever the
    /// relay is the test relay. Seeded once per host, so every test class may create its own <see cref="LabelApi"/> on a shared host.
    /// </summary>
    public static readonly Guid DefaultPrinterId = Guid.Parse("8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f");

    // Field initializers run in the primary constructor, before the first call of the test.
    private readonly bool _defaultPrinterSeeded = SeedDefaultPrinter(factory);

    public KilianFactory Factory => factory;

    public ArticleApi Articles { get; } = new(factory);

    // The default printer (with its private key) per database: a second LabelApi on the same host, or on a derived host that shares the
    // database, finds the printer in the database but needs the key of the first seeding to sign assertions.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SeededPrinter> Seeded = new();

    private static bool SeedDefaultPrinter(KilianFactory factory)
    {
        var printers = new PrinterApi(factory);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            if (!db.Printers.Any(printer => printer.Id == DefaultPrinterId))
            {
                var seeded = printers.SeedPrinter("Laden", isDefault: true, fixedId: DefaultPrinterId).GetAwaiter().GetResult();
                printers.ReportState(seeded, PrinterReportedStatus.Ready).GetAwaiter().GetResult();
                Seeded[factory.ConnectionString] = seeded;
            }
        }

        // Presence lives in the host's relay, so every host (also one derived from a shared database) connects the printer itself.
        if (factory.Services.GetRequiredService<ILabelRelay>() is TestLabelRelay)
        {
            printers.SetConnected(DefaultPrinterId, true);
        }

        return true;
    }

    /// <summary>The default printer as the connector of its installation sees it: the seeded printer with its certificate.</summary>
    private SeededPrinter DefaultPrinter() =>
        Seeded.TryGetValue(factory.ConnectionString, out var seeded)
            ? seeded
            : throw new InvalidOperationException("The default printer was not seeded by this test run.");

    /// <summary>
    /// The factory of the connector tests: E2E with the test-auth switch and the test relay. The in-process fake connector is off here
    /// (<c>Testing:FakeLabelConnector=false</c>), because these tests play the connector themselves.
    /// </summary>
    public static KilianFactory NewRelayFactory() => PrinterApi.NewFactory();

    /// <summary>E2E with the test-auth switch and the test relay, with the in-process fake connector on (research R12).</summary>
    public static KilianFactory NewFakeConnectorFactory() =>
        new("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "Test",
            ["Printers:CredentialStore"] = "Test",
        });

    public HttpClient Admin() => factory.CreateClientAs(Caller.Admin);

    /// <summary>The installation of <see cref="DefaultPrinterId"/>: the connector app token and a fresh printer assertion on every call.</summary>
    public HttpClient Connector() => new PrinterApi(factory).ConnectorClient(DefaultPrinter());

    /// <summary>The same installation, talking to a host derived from the factory (<c>WithWebHostBuilder</c>), e.g. to capture its logs.</summary>
    public HttpClient ConnectorOn(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host) =>
        new PrinterApi(factory).ConnectorClient(DefaultPrinter(), host);

    /// <summary>Connects the default printer on the relay of a derived host (presence lives in each host's relay).</summary>
    public void ConnectDefaultPrinterOn(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        if (host.Services.GetRequiredService<ILabelRelay>() is TestLabelRelay relay)
        {
            relay.SetConnected(DefaultPrinterId, true);
        }
    }

    public static string JobUrl(Guid jobId) => $"/api/printer-connector/jobs/{jobId}";

    public static string ResultUrl(Guid jobId) => $"/api/printer-connector/jobs/{jobId}/result";

    /// <summary>An article as created through the API, with its main EAN (the first listed one; null without EANs).</summary>
    public sealed record Article(Guid Id, string ETag, string? MainEan);

    /// <summary>A snapshot-relevant row of <c>LabelPrintJobs</c>.</summary>
    public sealed record JobRow(
        byte Status,
        string? Reason,
        string Items,
        DateTimeOffset CreatedAt,
        DateTimeOffset? FetchedAt,
        DateTimeOffset? CompletedAt,
        Guid? PrinterId);

    public async Task<Article> CreateArticle(HttpClient admin, ArticleApi.Seed seed, string[]? eans = null, decimal sellingPrice = 9.90m)
    {
        eans ??= [ArticleApi.NewEan()];
        var body = ArticleApi.Body(seed, null, new JsonObject
        {
            ["eans"] = Strings(eans),
            ["sellingPrice"] = sellingPrice,
        });
        var response = await admin.PostAsJsonAsync(ArticleApi.Url, body);
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        return new Article(json.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, eans.FirstOrDefault());
    }

    public static JsonArray Strings(params string[] values) => new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    public Task<ArticleApi.Seed> SeedMasterData(HttpClient admin) => Articles.SeedMasterData(admin);

    /// <summary>The body of a print to <see cref="DefaultPrinterId"/>.</summary>
    public static JsonObject PrintBody(Guid jobId, params (Guid ArticleId, int Count)[] items) => PrintBodyFor(DefaultPrinterId, jobId, items);

    /// <summary>The body of a print to the given printer (fields in contract order: <c>jobId</c>, <c>printerId</c>, <c>items</c>).</summary>
    public static JsonObject PrintBodyFor(Guid printerId, Guid jobId, params (Guid ArticleId, int Count)[] items) => new()
    {
        ["jobId"] = jobId.ToString(),
        ["printerId"] = printerId.ToString(),
        ["items"] = new JsonArray(items.Select(item => (JsonNode?)new JsonObject
        {
            ["articleId"] = item.ArticleId.ToString(),
            ["count"] = item.Count,
        }).ToArray()),
    };

    /// <summary>Sends <c>POST /api/label-prints</c> to <see cref="DefaultPrinterId"/> from the given client.</summary>
    public static Task<HttpResponseMessage> Print(HttpClient client, Guid jobId, params (Guid ArticleId, int Count)[] items) =>
        PrintFor(client, DefaultPrinterId, jobId, items);

    /// <summary>Sends <c>POST /api/label-prints</c> to the given printer from the given client.</summary>
    public static Task<HttpResponseMessage> PrintFor(HttpClient client, Guid printerId, Guid jobId, params (Guid ArticleId, int Count)[] items) =>
        client.PostAsync(PrintUrl, ArticleApi.Json(PrintBodyFor(printerId, jobId, items).ToJsonString()));

    public static Task<HttpResponseMessage> Fetch(HttpClient connector, Guid jobId) => connector.GetAsync(JobUrl(jobId));

    public static Task<HttpResponseMessage> Result(HttpClient connector, Guid jobId, string json) =>
        connector.PostAsync(ResultUrl(jobId), ArticleApi.Json(json));

    public static Task<JsonElement> ReadJson(HttpResponseMessage response) => ArticleApi.ReadJson(response);

    /// <summary>Decodes a gzip-compressed job document, as the connector reads it.</summary>
    public static async Task<JsonElement> ReadGzipDocument(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        await using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var output = new MemoryStream();
        await gzip.CopyToAsync(output);
        using var document = JsonDocument.Parse(output.ToArray());
        return document.RootElement.Clone();
    }

    public async Task<JobRow?> Job(Guid jobId)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status, Reason, Items, CreatedAt, FetchedAt, CompletedAt, PrinterId FROM LabelPrintJobs WHERE Id = @id";
        command.Parameters.AddWithValue("@id", jobId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new JobRow(
            reader.GetByte(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.GetString(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
            reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6));
    }

    public Task<int> JobRowCount(Guid jobId) =>
        Articles.Scalar<int>("SELECT COUNT(*) FROM LabelPrintJobs WHERE Id = @id", ("@id", jobId));

    /// <summary>
    /// Waits until the job row has <paramref name="status"/>. Fails at once when the print request has already completed, so a missing
    /// endpoint shows as its status code instead of a timeout.
    /// </summary>
    public async Task WaitForStatus(Guid jobId, LabelPrintStatus status, Task<HttpResponseMessage> print)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (true)
        {
            if (print.IsCompleted)
            {
                using var response = await print;
                Assert.Fail($"The print request completed with {(int)response.StatusCode} before job {jobId} reached {status}.");
            }

            var row = await Job(jobId);
            if (row?.Status == (byte)status)
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Job {jobId} did not reach {status} in time.");
            await Task.Delay(50);
        }
    }

    /// <summary>Prints the items as a job, plays the connector (fetch and result <c>sent</c>) and returns the response body of the print.</summary>
    public async Task<JsonElement> PrintAndSend(HttpClient admin, HttpClient connector, Guid jobId, params (Guid ArticleId, int Count)[] items)
    {
        var print = Print(admin, jobId, items);
        await WaitForStatus(jobId, LabelPrintStatus.Pending, print);
        using (var fetch = await Fetch(connector, jobId))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var result = await Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(System.Net.HttpStatusCode.NoContent, result.StatusCode);
        }

        using var response = await print.WaitAsync(Patience);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }
}

internal static class LabelRequestExtensions
{
    /// <summary>Adds an <c>If-Match</c> header with the given ETag.</summary>
    public static HttpRequestMessage WithIfMatch(this HttpRequestMessage request, string eTag)
    {
        request.Headers.TryAddWithoutValidation("If-Match", eTag);
        return request;
    }
}
