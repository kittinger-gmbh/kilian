using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Kilian.LabelConnector.Tests;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kilian.LabelConnector;

public sealed class KilianClientTests
{
    private const string BaseUrl = "https://kilian.test";
    private static readonly Guid JobId = Guid.Parse("6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01");

    private readonly FakeHttpHandler _handler = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeTokenCredential _credential;
    private readonly KilianClient _client;

    public KilianClientTests()
    {
        _credential = new FakeTokenCredential(_time, TimeSpan.FromHours(1));
        var options = new ConnectorOptions
        {
            KilianBaseUrl = BaseUrl,
            TenantId = "11111111-1111-1111-1111-111111111111",
            ClientId = "22222222-2222-2222-2222-222222222222",
            KilianScope = "api://33333333-3333-3333-3333-333333333333/.default",
            CertificateThumbprint = new string('A', 40),
            PrinterName = "DYMO LabelWriter 450",
        };
        _client = new KilianClient(new HttpClient(_handler), _credential, Options.Create(options), _time);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Gzipped(byte[] json)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        {
            gzip.Write(json);
        }

        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(output.ToArray()) };
        response.Content.Headers.ContentEncoding.Add("gzip");
        return response;
    }

    private static byte[] JobDocumentJson(int dpi, int copies, byte[] image)
    {
        var document = new
        {
            format = new { widthMm = 25.4, heightMm = 25.4, dpi },
            labels = new[] { new { copies, image = Convert.ToBase64String(image) } },
        };
        return JsonSerializer.SerializeToUtf8Bytes(document);
    }

    [Fact]
    public async Task Negotiate_returns_the_web_pubsub_url_with_a_bearer_token_for_the_scope()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, """{"url":"wss://pubsub.example.test/client/hubs/labels?access_token=t"}""");

        var url = await _client.NegotiateAsync(CancellationToken.None);

        Assert.Equal(new Uri("wss://pubsub.example.test/client/hubs/labels?access_token=t"), url);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(new Uri($"{BaseUrl}/api/label-connector/negotiate"), request.Url);
        Assert.Equal("Bearer token-1", request.Authorization);
        Assert.Equal("api://33333333-3333-3333-3333-333333333333/.default", Assert.Single(_credential.Scopes));
    }

    [Fact]
    public async Task The_token_is_cached_until_five_minutes_before_it_expires()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, """{"url":"wss://x/y"}""");

        await _client.NegotiateAsync(CancellationToken.None);
        await _client.NegotiateAsync(CancellationToken.None);
        Assert.Equal(1, _credential.Calls);

        _time.Advance(TimeSpan.FromMinutes(54));
        await _client.NegotiateAsync(CancellationToken.None);
        Assert.Equal(1, _credential.Calls);

        _time.Advance(TimeSpan.FromMinutes(2));
        await _client.NegotiateAsync(CancellationToken.None);
        Assert.Equal(2, _credential.Calls);
        Assert.Equal("Bearer token-2", _handler.Requests[^1].Authorization);
    }

    [Fact]
    public async Task Fetch_decodes_the_gzip_job_document()
    {
        var image = Golden.Read(Golden.Ean13);
        _handler.Respond = _ => Gzipped(JobDocumentJson(300, 2, image));

        var document = await _client.FetchJobAsync(JobId, CancellationToken.None);

        Assert.NotNull(document);
        Assert.Equal(25.4, document.Format.WidthMm);
        Assert.Equal(300, document.Format.Dpi);
        var label = Assert.Single(document.Labels);
        Assert.Equal(2, label.Copies);
        Assert.Equal(image, label.Image);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal(new Uri($"{BaseUrl}/api/label-connector/jobs/{JobId}"), request.Url);
        Assert.Equal(HttpMethod.Get, request.Method);
    }

    [Fact]
    public async Task Fetch_returns_null_on_410()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Gone);

        var document = await _client.FetchJobAsync(JobId, CancellationToken.None);

        Assert.Null(document);
    }

    [Fact]
    public async Task Fetch_throws_with_the_status_on_a_server_error()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => _client.FetchJobAsync(JobId, CancellationToken.None));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
    }

    [Fact]
    public async Task Fetch_passes_a_network_error_on_without_a_status()
    {
        _handler.Respond = _ => throw new HttpRequestException("connection reset");

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => _client.FetchJobAsync(JobId, CancellationToken.None));

        Assert.Null(error.StatusCode);
    }

    [Fact]
    public async Task Post_reports_sent_as_camel_case_json()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        await _client.PostResultAsync(JobId, JobOutcome.Sent, null, CancellationToken.None);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri($"{BaseUrl}/api/label-connector/jobs/{JobId}/result"), request.Url);
        Assert.Equal("""{"outcome":"sent"}""", request.Body);
    }

    [Fact]
    public async Task Post_reports_a_failure_with_its_reason()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        await _client.PostResultAsync(JobId, JobOutcome.Failed, JobFailureReason.PrinterOffline, CancellationToken.None);

        Assert.Equal("""{"outcome":"failed","reason":"printerOffline"}""", Assert.Single(_handler.Requests).Body);
    }

    [Fact]
    public async Task Post_throws_with_status_conflict_on_409()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Conflict);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            _client.PostResultAsync(JobId, JobOutcome.Sent, null, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
    }

    [Fact]
    public async Task Negotiate_throws_on_a_missing_url()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, "{}");

        await Assert.ThrowsAsync<InvalidDataException>(() => _client.NegotiateAsync(CancellationToken.None));
    }
}
