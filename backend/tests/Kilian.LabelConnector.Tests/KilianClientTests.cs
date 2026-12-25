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
    private static readonly Guid PrinterId = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private static readonly Guid JobId = Guid.Parse("6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01");

    private readonly FakeHttpHandler _handler = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly System.Security.Cryptography.X509Certificates.X509Certificate2 _certificate;
    private readonly FakeTokenCredential _credential;
    private readonly KilianClient _client;

    public KilianClientTests()
    {
        _certificate = Kilian.TestSupport.TestCertificates.Create(PrinterId, now: _time.GetUtcNow());
        _credential = new FakeTokenCredential(_time, TimeSpan.FromHours(1));
        var options = new ConnectorOptions
        {
            KilianBaseUrl = BaseUrl,
            TenantId = "11111111-1111-1111-1111-111111111111",
            ClientId = "22222222-2222-2222-2222-222222222222",
            KilianScope = "api://33333333-3333-3333-3333-333333333333/.default",
            CertificateThumbprint = new string('A', 40),
            PrinterName = "DYMO LabelWriter 450",
            PrinterId = PrinterId.ToString("D"),
        };
        var signer = new PrinterAssertionSigner(_certificate, Options.Create(options), _time);
        _client = new KilianClient(new HttpClient(_handler), _credential, Options.Create(options), _time, signer);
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
        Assert.Equal(new Uri($"{BaseUrl}/api/printer-connector/negotiate"), request.Url);
        Assert.Equal("Bearer token-1", request.Authorization);
        Assert.Equal("api://33333333-3333-3333-3333-333333333333/.default", Assert.Single(_credential.Scopes));
    }

    [Fact]
    public async Task Every_call_carries_a_fresh_printer_assertion_next_to_the_bearer_token()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, """{"url":"wss://x/y"}""");

        await _client.NegotiateAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(30));
        await _client.NegotiateAsync(CancellationToken.None);

        Assert.All(_handler.Requests, request => Assert.Equal(3, request.PrinterAssertion!.Split('.').Length));
        Assert.NotEqual(_handler.Requests[0].PrinterAssertion, _handler.Requests[1].PrinterAssertion);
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
        Assert.Equal(25.4, document.Format!.WidthMm);
        Assert.Equal(300, document.Format!.Dpi);
        var label = Assert.Single(document.Labels);
        Assert.Equal(2, label.Copies);
        Assert.Equal(image, label.Image);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal(new Uri($"{BaseUrl}/api/printer-connector/jobs/{JobId}"), request.Url);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(3, request.PrinterAssertion!.Split('.').Length);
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
        Assert.Equal(new Uri($"{BaseUrl}/api/printer-connector/jobs/{JobId}/result"), request.Url);
        Assert.Equal(3, request.PrinterAssertion!.Split('.').Length);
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

    [Fact]
    public async Task PutState_sends_the_report_to_the_state_endpoint_with_assertion()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        await _client.PutStateAsync(StateReport.Of(ReportedStatus.NoLabels), CancellationToken.None);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal(new Uri($"{BaseUrl}/api/printer-connector/state"), request.Url);
        Assert.Equal("Bearer token-1", request.Authorization);
        Assert.Equal(3, request.PrinterAssertion!.Split('.').Length);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("noLabels", body.RootElement.GetProperty("status").GetString());
        Assert.False(body.RootElement.TryGetProperty("message", out _));
        Assert.Equal(JsonValueKind.Array, body.RootElement.GetProperty("queue").ValueKind);
        Assert.Equal(0, body.RootElement.GetProperty("queueMore").GetInt32());
    }

    [Fact]
    public async Task PutState_carries_the_error_message()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        await _client.PutStateAsync(StateReport.Of(ReportedStatus.Error, "Papierstau"), CancellationToken.None);

        using var body = JsonDocument.Parse(Assert.Single(_handler.Requests).Body);
        Assert.Equal("error", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("Papierstau", body.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task PutState_throws_with_the_status_code_on_a_refusal()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => _client.PutStateAsync(StateReport.Of(ReportedStatus.Ready), CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
    }

    [Fact]
    public async Task PostCommandResult_sends_done_with_counts_to_the_command_endpoint()
    {
        var commandId = Guid.Parse("7a1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a02");
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        await _client.PostCommandResultAsync(commandId, CommandResult.Done(2, 27), CancellationToken.None);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri($"{BaseUrl}/api/printer-connector/commands/{commandId}/result"), request.Url);
        Assert.Equal(3, request.PrinterAssertion!.Split('.').Length);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("done", body.RootElement.GetProperty("outcome").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("removedJobs").GetInt32());
        Assert.Equal(27, body.RootElement.GetProperty("removedLabels").GetInt32());
    }

    [Fact]
    public async Task PostCommandResult_sends_failed_without_counts_and_throws_with_the_status_on_a_409()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Conflict);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => _client.PostCommandResultAsync(Guid.NewGuid(), CommandResult.Failed, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Conflict, exception.StatusCode);
        using var body = JsonDocument.Parse(Assert.Single(_handler.Requests).Body);
        Assert.Equal("failed", body.RootElement.GetProperty("outcome").GetString());
        Assert.False(body.RootElement.TryGetProperty("removedJobs", out _));
    }

    [Fact]
    public async Task Two_clients_in_one_process_assert_their_own_printer_on_the_job_calls()
    {
        var otherId = Guid.Parse("01930000-0000-7000-8000-000000000002");
        using var otherCertificate = Kilian.TestSupport.TestCertificates.Create(otherId, now: _time.GetUtcNow());
        var otherHandler = new FakeHttpHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.Gone) };
        var otherOptions = new ConnectorOptions
        {
            KilianBaseUrl = BaseUrl,
            TenantId = "11111111-1111-1111-1111-111111111111",
            ClientId = "22222222-2222-2222-2222-222222222222",
            KilianScope = "api://33333333-3333-3333-3333-333333333333/.default",
            CertificateThumbprint = new string('B', 40),
            PrinterName = "Zweiter Drucker",
            PrinterId = otherId.ToString("D"),
        };
        var other = new KilianClient(
            new HttpClient(otherHandler),
            new FakeTokenCredential(_time, TimeSpan.FromHours(1)),
            Options.Create(otherOptions),
            _time,
            new PrinterAssertionSigner(otherCertificate, Options.Create(otherOptions), _time));
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Gone);

        await _client.FetchJobAsync(JobId, CancellationToken.None);
        await other.FetchJobAsync(JobId, CancellationToken.None);

        Assert.Equal(PrinterId.ToString("D"), Subject(Assert.Single(_handler.Requests).PrinterAssertion!));
        Assert.Equal(otherId.ToString("D"), Subject(Assert.Single(otherHandler.Requests).PrinterAssertion!));
    }

    private static string Subject(string jws)
    {
        var payload = jws.Split('.')[1].Replace('-', '+').Replace('_', '/');
        using var document = JsonDocument.Parse(Convert.FromBase64String(payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=')));
        return document.RootElement.GetProperty("sub").GetString()!;
    }
}
