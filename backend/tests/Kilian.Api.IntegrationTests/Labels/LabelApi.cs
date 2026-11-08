using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// Shared helpers of the label printing tests (feature 006): article seeding through the API, the user calls
/// (<c>POST /api/label-prints</c>), the connector calls (negotiate, fetch, result), and the job rows read from the database.
/// The connector is played by the test itself with a connector token; the relay is the test relay (<c>LabelPrinting:Relay=Test</c>).
/// </summary>
internal sealed class LabelApi(KilianFactory factory)
{
    public const string PrintUrl = "/api/label-prints";
    public const string NegotiateUrl = "/api/label-connector/negotiate";

    /// <summary>How long a test waits for a background print request before it fails (real time, not the fake clock).</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public KilianFactory Factory => factory;

    public ArticleApi Articles { get; } = new(factory);

    /// <summary>
    /// The factory of the connector tests: E2E with the test-auth switch and the test relay. The in-process fake connector is off here
    /// (<c>Testing:FakeLabelConnector=false</c>), because these tests play the connector themselves.
    /// </summary>
    public static KilianFactory NewRelayFactory() =>
        new("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "Test",
            ["Testing:FakeLabelConnector"] = "false",
        });

    /// <summary>E2E with the test-auth switch and the test relay, with the in-process fake connector on (research R12).</summary>
    public static KilianFactory NewFakeConnectorFactory() =>
        new("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "Test",
        });

    public HttpClient Admin() => factory.CreateClientAs(Caller.Admin);

    public HttpClient Connector() => factory.CreateClientAs(Caller.LabelConnector);

    public static string JobUrl(Guid jobId) => $"/api/label-connector/jobs/{jobId}";

    public static string ResultUrl(Guid jobId) => $"/api/label-connector/jobs/{jobId}/result";

    /// <summary>An article as created through the API, with its main EAN (the first listed one; null without EANs).</summary>
    public sealed record Article(Guid Id, string ETag, string? MainEan);

    /// <summary>A snapshot-relevant row of <c>LabelPrintJobs</c>.</summary>
    public sealed record JobRow(byte Status, string? Reason, string Items, DateTimeOffset CreatedAt, DateTimeOffset? FetchedAt, DateTimeOffset? CompletedAt);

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

    public static JsonObject PrintBody(Guid jobId, params (Guid ArticleId, int Count)[] items) => new()
    {
        ["jobId"] = jobId.ToString(),
        ["items"] = new JsonArray(items.Select(item => (JsonNode?)new JsonObject
        {
            ["articleId"] = item.ArticleId.ToString(),
            ["count"] = item.Count,
        }).ToArray()),
    };

    /// <summary>Sends <c>POST /api/label-prints</c> from the given client.</summary>
    public static Task<HttpResponseMessage> Print(HttpClient client, Guid jobId, params (Guid ArticleId, int Count)[] items) =>
        client.PostAsync(PrintUrl, ArticleApi.Json(PrintBody(jobId, items).ToJsonString()));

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
        command.CommandText = "SELECT Status, Reason, Items, CreatedAt, FetchedAt, CompletedAt FROM LabelPrintJobs WHERE Id = @id";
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
            reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5));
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
