using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Kilian.Api.Fiscal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>
/// Tests of <see cref="FiscalCloudClient"/> (feature 012, T119, research R26) against a fake <see cref="HttpMessageHandler"/>. No real
/// fiskaltrust call. The secrets in these tests are fake values.
/// </summary>
public sealed class FiscalCloudClientTests
{
    private const string BaseUrl = "https://possystem-api-sandbox.fiskaltrust.eu/v2";
    private const string PosSystemId = "11111111-2222-3333-4444-555555555555";
    private const string CashBoxId = "9b1e2c3d-4f5a-4b6c-8d7e-0f1a2b3c4d5e";
    private const string AccessToken = "test-access-token-not-real-7f3c";
    private const string Placeholder = "00000000-0000-0000-0000-000000000000";
    private const string OperationId = "0c8f7e6d-5a4b-4c3d-9e2f-1a0b9c8d7e6f";

    private static readonly string FrozenBody =
        $"{{\"ftCashBoxID\":\"{Placeholder}\",\"ftQueueID\":\"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee\",\"ftPosSystemId\":\"{PosSystemId}\",\"cbReceiptReference\":\"KASSE-1-42\"}}";

    [Fact]
    public async Task Sign_PostsToSignWithTheFourHeaders()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.OK, "{\"ok\":true}");

        await Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"{BaseUrl}/sign", sent.Url);
        Assert.Equal(CashBoxId, sent.Headers["x-cashbox-id"]);
        Assert.Equal(AccessToken, sent.Headers["x-cashbox-accesstoken"]);
        Assert.Equal(PosSystemId, sent.Headers["x-possystem-id"]);
        Assert.Equal(OperationId, sent.Headers["x-operation-id"]);
    }

    [Fact]
    public async Task Echo_PostsToEcho()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.OK, "{}");

        await Client(handler).EchoAsync(CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"{BaseUrl}/echo", sent.Url);
        Assert.Equal(CashBoxId, sent.Headers["x-cashbox-id"]);
        Assert.Equal(AccessToken, sent.Headers["x-cashbox-accesstoken"]);
        Assert.Equal(PosSystemId, sent.Headers["x-possystem-id"]);
        Assert.True(Guid.TryParse(sent.Headers["x-operation-id"], out _));
    }

    [Fact]
    public async Task Journal_PostsToJournal()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.OK, "{}");

        await Client(handler).JournalAsync(FrozenBody, CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"{BaseUrl}/journal", sent.Url);
        Assert.Equal(AccessToken, sent.Headers["x-cashbox-accesstoken"]);
        Assert.True(Guid.TryParse(sent.Headers["x-operation-id"], out _));
    }

    [Fact]
    public async Task Sign_ReplacesOnlyThePlaceholderOfTheCashBoxField()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.OK, "{}");

        await Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        var expected = FrozenBody.Replace($"\"ftCashBoxID\":\"{Placeholder}\"", $"\"ftCashBoxID\":\"{CashBoxId}\"", StringComparison.Ordinal);
        Assert.Equal(expected, sent.Body);
    }

    [Fact]
    public async Task Sign_LeavesAPlaceholderInAnotherFieldUntouched()
    {
        var body = $"{{\"ftCashBoxID\":\"{Placeholder}\",\"cbReceiptReference\":\"{Placeholder}\"}}";
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.OK, "{}");

        await Client(handler).SignAsync(body, Guid.Parse(OperationId), CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal($"{{\"ftCashBoxID\":\"{CashBoxId}\",\"cbReceiptReference\":\"{Placeholder}\"}}", sent.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"ftState\":\"0x0\"}")]
    [InlineData(HttpStatusCode.Created, "{\"ftReceiptNumber\":42}")]
    [InlineData(HttpStatusCode.Conflict, "{\"message\":\"different body\"}")]
    public async Task Sign_PassesTheStatusAndBodyOfTheSuccessAndConflictAnswersBackUnchanged(HttpStatusCode status, string answer)
    {
        var handler = new FakeCloudHandler();
        handler.Reply(status, answer);

        var response = await Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None);

        Assert.Equal((int)status, response.StatusCode);
        Assert.Equal(answer, response.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Sign_Rejected_CredentialsAreCredentialsRejected(HttpStatusCode status)
    {
        var handler = new FakeCloudHandler();
        handler.Reply(status, "{}");

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.CredentialsRejected, error.Kind);
        Assert.Equal((int)status, error.StatusCode);
    }

    [Fact]
    public async Task Sign_TooManyRequests_IsRateLimitedWithRetryAfter()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.TooManyRequests, "{}", response => response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7)));

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.RateLimited, error.Kind);
        Assert.Equal(TimeSpan.FromSeconds(7), error.RetryAfter);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Sign_ServerErrors_AreUnreachable(HttpStatusCode status)
    {
        var handler = new FakeCloudHandler();
        handler.Reply(status, "{}");

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.Unreachable, error.Kind);
    }

    [Fact]
    public async Task Sign_NetworkError_IsUnreachable()
    {
        var handler = new FakeCloudHandler { Throws = new HttpRequestException("network down") };

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.Unreachable, error.Kind);
    }

    [Fact]
    public async Task Sign_Timeout_IsUnreachable()
    {
        var handler = new FakeCloudHandler { Throws = new TaskCanceledException("timeout") };

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.Unreachable, error.Kind);
    }

    [Fact]
    public async Task Sign_BadRequest_IsBadRequest()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.BadRequest, "{}");

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.BadRequest, error.Kind);
    }

    [Fact]
    public async Task Sign_WhenNotEnabled_IsNotConfiguredAndSendsNothing()
    {
        var handler = new FakeCloudHandler();
        var options = ValidOptions();
        options.Enabled = false;

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => ClientWith(handler, options).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.NotConfigured, error.Kind);
        Assert.Empty(handler.Sent);
    }

    [Theory]
    [InlineData("base")]
    [InlineData("pos")]
    [InlineData("cashbox")]
    [InlineData("token")]
    public async Task Echo_WithAMissingValue_IsNotConfiguredAndSendsNothing(string missing)
    {
        var handler = new FakeCloudHandler();
        var options = ValidOptions();
        switch (missing)
        {
            case "base": options.BaseUrl = null; break;
            case "pos": options.PosSystemId = " "; break;
            case "cashbox": options.CashBoxId = null; break;
            case "token": options.AccessToken = ""; break;
        }

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => ClientWith(handler, options).EchoAsync(CancellationToken.None));

        Assert.Equal(FiscalCloudErrorKind.NotConfigured, error.Kind);
        Assert.Empty(handler.Sent);
    }

    [Fact]
    public async Task Logs_And_Exceptions_NeverContainTheSecrets()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.Unauthorized, $"{{\"echo\":\"{AccessToken}\"}}");
        var logger = new CapturingLogger<FiscalCloudClient>();

        var error = await Assert.ThrowsAsync<FiscalCloudException>(() => Client(handler, logger).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None));

        Assert.NotEmpty(logger.Messages);
        foreach (var text in logger.Messages.Append(error.Message).Append(error.ToString()))
        {
            Assert.DoesNotContain(AccessToken, text);
            Assert.DoesNotContain(CashBoxId, text);
            Assert.DoesNotContain(PosSystemId, text);
            Assert.DoesNotContain("cbReceiptReference", text);
        }
    }

    [Fact]
    public async Task Logs_OnlyTheOperationStatusAndDuration()
    {
        var handler = new FakeCloudHandler();
        handler.Reply(HttpStatusCode.OK, "{}");
        var logger = new CapturingLogger<FiscalCloudClient>();

        await Client(handler, logger).SignAsync(FrozenBody, Guid.Parse(OperationId), CancellationToken.None);

        var line = Assert.Single(logger.Messages);
        Assert.Contains("sign", line);
        Assert.Contains("200", line);
        Assert.Contains("ms", line);
        Assert.DoesNotContain(OperationId, line);
    }

    private static FiscalCloudOptions ValidOptions() => new()
    {
        Enabled = true,
        BaseUrl = BaseUrl,
        PosSystemId = PosSystemId,
        CashBoxId = CashBoxId,
        AccessToken = AccessToken,
    };

    private static FiscalCloudClient Client(FakeCloudHandler handler, ILogger<FiscalCloudClient>? logger = null) =>
        ClientWith(handler, ValidOptions(), logger);

    private static FiscalCloudClient ClientWith(FakeCloudHandler handler, FiscalCloudOptions options, ILogger<FiscalCloudClient>? logger = null) =>
        new(new HttpClient(handler), Options.Create(options), logger ?? new CapturingLogger<FiscalCloudClient>());

    private sealed record SentRequest(HttpMethod Method, string Url, Dictionary<string, string> Headers, string Body);

    /// <summary>Records each request and answers with the configured reply, or throws <see cref="Throws"/>.</summary>
    private sealed class FakeCloudHandler : HttpMessageHandler
    {
        private HttpStatusCode _status = HttpStatusCode.OK;
        private string _body = "{}";
        private Action<HttpResponseMessage>? _decorate;

        public List<SentRequest> Sent { get; } = [];

        public Exception? Throws { get; init; }

        public void Reply(HttpStatusCode status, string body, Action<HttpResponseMessage>? decorate = null)
        {
            _status = status;
            _body = body;
            _decorate = decorate;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            Sent.Add(new SentRequest(request.Method, request.RequestUri!.ToString(), headers, body));
            if (Throws is not null)
            {
                throw Throws;
            }

            var response = new HttpResponseMessage(_status) { Content = new StringContent(_body, Encoding.UTF8, "application/json") };
            _decorate?.Invoke(response);
            return response;
        }
    }

    /// <summary>Keeps the formatted text of every log line so the tests can check what would reach the log.</summary>
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
