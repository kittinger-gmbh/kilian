using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.SumUp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kilian.Api.UnitTests.SumUp;

/// <summary>
/// Contract tests of <see cref="SumUpClient"/> against the documented shapes (T011, research R13): an <see cref="HttpMessageHandler"/> stub
/// replays the JSON fixtures in <c>SumUp/Fixtures</c>. No real SumUp call. Keys and passcodes in these tests are fake values.
/// </summary>
public sealed class SumUpClientTests
{
    private const string MerchantCode = "MTEST1234";
    private const string ApiKey = "test-api-key-7f3c-not-real";
    private const string AffiliateKey = "test-affiliate-key-91aa-not-real";
    private const string Passcode = "4826";
    private const string ReaderId = "rdr_TEST0001";
    private const string Merchant = "/v0.1/merchants/MTEST1234";

    private static readonly Uri BaseUri = new("https://api.sumup.com");

    [Fact]
    public async Task PairReader_PostsTheCodeAndName_AndParsesTheReader()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Created, Fixture("create-reader-201.json"));
        var client = Client(handler);

        var result = await client.PairReaderAsync("TEST0001", "Solo Theke", CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"{Merchant}/readers", sent.Path);
        Assert.Equal($"Bearer {ApiKey}", sent.Authorization);
        using var body = JsonDocument.Parse(sent.Body!);
        Assert.Equal("TEST0001", body.RootElement.GetProperty("pairing_code").GetString());
        Assert.Equal("Solo Theke", body.RootElement.GetProperty("name").GetString());
        Assert.True(result.IsSuccess);
        Assert.Equal(ReaderId, result.Value!.Id);
        Assert.Equal("SN-TEST-0001", result.Value.DeviceIdentifier);
        Assert.Equal("solo", result.Value.DeviceModel);
    }

    [Fact]
    public async Task PairReader_UnknownCode_IsPairingCodeInvalid()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.NotFound, Fixture("create-reader-404.json"));

        var result = await Client(handler).PairReaderAsync("NOPE0000", "Solo", CancellationToken.None);

        Assert.Equal("pairingCodeInvalid", result.Failure!.Code);
    }

    [Fact]
    public async Task RenameReader_PatchesTheName()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, "{}");

        var result = await Client(handler).RenameReaderAsync(ReaderId, "Solo Kasse", CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Patch, sent.Method);
        Assert.Equal($"{Merchant}/readers/{ReaderId}", sent.Path);
        Assert.Equal("Solo Kasse", JsonDocument.Parse(sent.Body!).RootElement.GetProperty("name").GetString());
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task DeleteReader_NotFoundCountsAsRemoved()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.NotFound, Fixture("create-reader-404.json"));

        var result = await Client(handler).DeleteReaderAsync(ReaderId, CancellationToken.None);

        Assert.Equal(HttpMethod.Delete, handler.Sent.Single().Method);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task SetMenuLock_PatchesTheSettingsWithTheEnabledLockAndPasscode()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, "{}");

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Patch, sent.Method);
        Assert.Equal($"{Merchant}/readers/{ReaderId}/settings", sent.Path);
        var menuLock = JsonDocument.Parse(sent.Body!).RootElement.GetProperty("menu_lock");
        Assert.True(menuLock.GetProperty("enabled").GetBoolean());
        Assert.Equal(Passcode, menuLock.GetProperty("passcode").GetString());
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task SetMenuLock_OldFirmware_IsUnsupportedFirmware()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, Fixture("settings-unsupported-firmware.json"));

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.Equal("unsupportedFirmware", result.Failure!.Code);
    }

    [Fact]
    public async Task GetStatus_Online_ParsesStatusStateAndFirmware()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture("status-online.json"));

        var result = await Client(handler).GetStatusAsync(ReaderId, CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal($"{Merchant}/readers/{ReaderId}/status", sent.Path);
        Assert.Null(sent.Body);
        Assert.Equal("ONLINE", result.Value!.Status);
        Assert.Equal("IDLE", result.Value.State);
        Assert.Equal("3.3.44.0", result.Value.FirmwareVersion);
        Assert.Equal(82.5m, result.Value.BatteryLevel); // percent, as documented
        Assert.Equal("Wi-Fi", result.Value.ConnectionType);
    }

    [Fact]
    public async Task GetStatus_Offline_ParsesOffline()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture("status-offline.json"));

        var result = await Client(handler).GetStatusAsync(ReaderId, CancellationToken.None);

        Assert.Equal("OFFLINE", result.Value!.Status);
    }

    [Fact]
    public async Task CreateCheckout_SendsTheCentsAffiliateAndNoReturnUrlOrTips()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Created, Fixture("checkout-201.json"));

        var result = await Client(handler).CreateCheckoutAsync(
            ReaderId,
            new CheckoutRequest(4730, "KILIAN Kassa 1 #3f2c", "3f2c0000-0000-7000-8000-000000000001"),
            CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"{Merchant}/readers/{ReaderId}/checkout", sent.Path);
        Assert.Equal($"Bearer {ApiKey}", sent.Authorization);
        using var body = JsonDocument.Parse(sent.Body!);
        var root = body.RootElement;
        var amount = root.GetProperty("total_amount");
        Assert.Equal("EUR", amount.GetProperty("currency").GetString());
        Assert.Equal(4730, amount.GetProperty("value").GetInt64());
        Assert.Equal(2, amount.GetProperty("minor_unit").GetInt32());
        Assert.Equal("KILIAN Kassa 1 #3f2c", root.GetProperty("description").GetString());
        var affiliate = root.GetProperty("affiliate");
        Assert.Equal("at.kittinger.kilian", affiliate.GetProperty("app_id").GetString());
        Assert.Equal(AffiliateKey, affiliate.GetProperty("key").GetString());
        Assert.Equal("3f2c0000-0000-7000-8000-000000000001", affiliate.GetProperty("foreign_transaction_id").GetString());
        Assert.False(root.TryGetProperty("return_url", out _));
        Assert.False(root.TryGetProperty("tip_rates", out _));
        Assert.True(result.IsSuccess);
        Assert.Equal("chk_TEST0001", result.Value!.CheckoutId);
        Assert.Equal("ctid_TEST0001", result.Value.ClientTransactionId);
    }

    [Fact]
    public async Task CreateCheckout_ReaderBusy_IsTerminalBusy()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Conflict, Fixture("checkout-reader-busy.json"));

        var result = await Client(handler).CreateCheckoutAsync(ReaderId, Checkout(), CancellationToken.None);

        Assert.Equal("terminalBusy", result.Failure!.Code);
    }

    [Fact]
    public async Task CreateCheckout_ReaderOffline_IsTerminalOffline()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, Fixture("checkout-reader-offline.json"));

        var result = await Client(handler).CreateCheckoutAsync(ReaderId, Checkout(), CancellationToken.None);

        Assert.Equal("terminalOffline", result.Failure!.Code);
    }

    [Theory]
    [InlineData("pending", SumUpCheckoutStatus.Pending)]
    [InlineData("successful", SumUpCheckoutStatus.Successful)]
    [InlineData("failed", SumUpCheckoutStatus.Failed)]
    [InlineData("cancelled", SumUpCheckoutStatus.Cancelled)]
    public async Task GetCheckout_ParsesEveryDocumentedStatus(string fixture, SumUpCheckoutStatus expected)
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture($"get-checkout-{fixture}.json"));

        var result = await Client(handler).GetCheckoutAsync(ReaderId, "chk_TEST0001", CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal($"{Merchant}/readers/{ReaderId}/checkout/chk_TEST0001", sent.Path);
        Assert.Equal(expected, result.Value!.Status);
    }

    [Fact]
    public async Task Terminate_PostsAndAcceptsTheAcknowledgement()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Accepted, Fixture("terminate-202.json"));

        var result = await Client(handler).TerminateAsync(ReaderId, CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"{Merchant}/readers/{ReaderId}/terminate", sent.Path);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task FindTransaction_QueriesByClientTransactionId_AndParsesTheTransaction()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture("transactions-by-ctid.json"));

        var result = await Client(handler).FindTransactionAsync("ctid_TEST0001", CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("/v2.1/merchants/MTEST1234/transactions?client_transaction_id=ctid_TEST0001", sent.Path);
        Assert.Equal("tx_TEST0001", result.Value!.Id);
        Assert.Equal("TLAB1234XY", result.Value.TransactionCode);
        Assert.Equal("SUCCESSFUL", result.Value.Status);
        Assert.Equal(47.30m, result.Value.Amount);
    }

    // Feature 012, T075 (research R22): the card brand and the last four digits come from `card.type` and `card.last_4_digits` of the
    // transaction. The fixture has the documented shape of the answer (spike S1 replaces it with a recorded one).
    [Fact]
    public async Task FindTransaction_WithCard_ParsesTheBrandAndTheLastFourDigits()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture("transaction-with-card.json"));

        var result = await Client(handler).FindTransactionAsync("ctid_TEST0002", CancellationToken.None);

        Assert.Equal("tx_TEST0002", result.Value!.Id);
        Assert.Equal("TLAB5678XY", result.Value.TransactionCode);
        Assert.Equal("VISA", result.Value.CardType);
        Assert.Equal("4242", result.Value.CardLast4);
    }

    [Fact]
    public async Task FindTransaction_WithoutCard_HasNoBrandAndNoDigits()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture("transactions-by-ctid.json"));

        var result = await Client(handler).FindTransactionAsync("ctid_TEST0001", CancellationToken.None);

        Assert.Equal("TLAB1234XY", result.Value!.TransactionCode);
        Assert.Null(result.Value.CardType);
        Assert.Null(result.Value.CardLast4);
    }

    [Theory]
    [InlineData("""{"last_4_digits":"4242"}""", null, "4242")]
    [InlineData("""{"type":"MASTERCARD"}""", "MASTERCARD", null)]
    [InlineData("""{}""", null, null)]
    [InlineData("""null""", null, null)]
    [InlineData("""{"type":"VISA","last_4_digits":"424"}""", "VISA", null)]
    [InlineData("""{"type":"VISA","last_4_digits":"42424"}""", "VISA", null)]
    [InlineData("""{"type":"VISA","last_4_digits":"42a2"}""", "VISA", null)]
    [InlineData("""{"type":"VISA","last_4_digits":"    "}""", "VISA", null)]
    [InlineData("""{"type":"VISA","last_4_digits":4242}""", "VISA", null)]
    [InlineData("""{"type":"","last_4_digits":"4242"}""", null, "4242")]
    [InlineData("""{"type":"A-VERY-LONG-CARD-SCHEME-NAME","last_4_digits":"4242"}""", null, "4242")]
    [InlineData("""{"type":7,"last_4_digits":"4242"}""", null, "4242")]
    [InlineData("""[]""", null, null)]
    public async Task FindTransaction_CardDataThatIsMissingOrMalformed_IsNull(string card, string? expectedType, string? expectedLast4)
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, $$"""{"id":"tx_X","transaction_code":"TC1","status":"SUCCESSFUL","amount":10.00,"card":{{card}}}""");

        var result = await Client(handler).FindTransactionAsync("ctid_X", CancellationToken.None);

        Assert.Equal("tx_X", result.Value!.Id);
        Assert.Equal(expectedType, result.Value.CardType);
        Assert.Equal(expectedLast4, result.Value.CardLast4);
    }

    [Fact]
    public async Task FindTransaction_NeverLogsTheCardData()
    {
        var logger = new CapturingLogger();
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, Fixture("transaction-with-card.json"));

        await Client(handler, logger).FindTransactionAsync("ctid_TEST0002", CancellationToken.None);

        Assert.NotEmpty(logger.Entries);
        Assert.All(logger.Entries, entry =>
        {
            Assert.DoesNotContain("4242", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("VISA", entry.Message, StringComparison.Ordinal);
        });
    }

    // The single-transaction GET answers 404 {"error_code":"NOT_FOUND"} when SumUp has no transaction for the id: that is "none
    // yet", never an unpaired reader.
    [Fact]
    public async Task FindTransaction_NotFound_IsNoTransaction()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.NotFound, Fixture("transactions-not-found.json"));

        var result = await Client(handler).FindTransactionAsync("ctid_TEST0001", CancellationToken.None);

        Assert.Null(result.Failure);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task SetMenuLock_Unknown422_IsActionFailed()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, Fixture("settings-422-unknown.json"));

        var result = await Client(handler).SetMenuLockAsync(ReaderId, "4821", CancellationToken.None);

        Assert.Equal("actionFailed", result.Failure!.Code);
    }

    [Fact]
    public async Task Refund_PostsAnEmptyBodyToTheTransaction()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Created, Fixture("refund-201.json"));

        var result = await Client(handler).RefundAsync("tx_TEST0001", CancellationToken.None);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"/v1.0/merchants/MTEST1234/payments/tx_TEST0001/refunds", sent.Path);
        Assert.True(string.IsNullOrEmpty(sent.Body));
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Refund_Forbidden_IsRefundNotAllowed()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Forbidden, """{"detail":"not allowed to make a refund"}""");

        var result = await Client(handler).RefundAsync("tx_TEST0001", CancellationToken.None);

        Assert.Equal("refundNotAllowed", result.Failure!.Code);
    }

    [Fact]
    public async Task Refund_Conflict_IsNotRefundable()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Conflict, Fixture("refund-409.json"));

        var result = await Client(handler).RefundAsync("tx_TEST0001", CancellationToken.None);

        Assert.Equal("notRefundable", result.Failure!.Code);
    }

    [Fact]
    public async Task GetStatus_ServerErrorOnce_IsRetriedOnceAndSucceeds()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.ServiceUnavailable, "");
        handler.Reply(HttpStatusCode.OK, Fixture("status-online.json"));

        var result = await Client(handler).GetStatusAsync(ReaderId, CancellationToken.None);

        Assert.Equal(2, handler.Sent.Count);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task GetStatus_ServerErrorTwice_IsServiceUnavailableAfterOneRetry()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.InternalServerError, "");
        handler.Reply(HttpStatusCode.InternalServerError, "");

        var result = await Client(handler).GetStatusAsync(ReaderId, CancellationToken.None);

        Assert.Equal(2, handler.Sent.Count);
        Assert.Equal("serviceUnavailable", result.Failure!.Code);
    }

    [Fact]
    public async Task SetMenuLock_ServerError_IsNotRetried()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.ServiceUnavailable, "");

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.Single(handler.Sent);
        Assert.Equal("serviceUnavailable", result.Failure!.Code);
    }

    // R17: the answer to the lock PATCH is the only source of the menu lock support; every outcome maps to exactly one code.
    [Fact]
    public async Task SetMenuLock_UnsupportedModel_IsUnsupportedModel()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, """{"errors":[{"code":"UNSUPPORTED_DEVICE_MODEL","message":"model"}]}""");

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.Equal("unsupportedModel", result.Failure!.Code);
    }

    [Fact]
    public async Task SetMenuLock_ReaderOffline_IsTerminalOffline()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, Fixture("checkout-reader-offline.json"));

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.Equal("terminalOffline", result.Failure!.Code);
    }

    [Fact]
    public async Task SetMenuLock_OtherUnprocessableAnswer_IsActionFailed()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, Fixture("settings-422-unknown.json"));

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.Equal("actionFailed", result.Failure!.Code);
    }

    [Fact]
    public async Task SetMenuLock_NetworkError_IsServiceUnavailable()
    {
        var handler = new ScriptedHandler();
        handler.Throw(new HttpRequestException("connection reset"));

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.Single(handler.Sent);
        Assert.Equal("serviceUnavailable", result.Failure!.Code);
    }

    [Fact]
    public async Task SetMenuLock_Success_ReadsNoFirmwareOrStatusField()
    {
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, """{"firmware_version":"0.0.1","status":"OFFLINE"}""");

        var result = await Client(handler).SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(handler.Sent);
    }

    [Fact]
    public async Task CreateCheckout_Timeout_IsServiceUnavailableWithoutRetry()
    {
        var handler = new ScriptedHandler();
        handler.Throw(new TaskCanceledException("The request timed out."));

        var result = await Client(handler).CreateCheckoutAsync(ReaderId, Checkout(), CancellationToken.None);

        Assert.Single(handler.Sent);
        Assert.Equal("serviceUnavailable", result.Failure!.Code);
    }

    [Fact]
    public async Task GetStatus_NetworkError_IsServiceUnavailable()
    {
        var handler = new ScriptedHandler();
        handler.Throw(new HttpRequestException("connection reset"));
        handler.Throw(new HttpRequestException("connection reset"));

        var result = await Client(handler).GetStatusAsync(ReaderId, CancellationToken.None);

        Assert.Equal("serviceUnavailable", result.Failure!.Code);
    }

    [Fact]
    public async Task Unauthorized_IsConfiguration_AndLogsAnError()
    {
        var logger = new CapturingLogger();
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.Unauthorized, """{"detail":"invalid api key"}""");

        var result = await Client(handler, logger).GetCheckoutAsync(ReaderId, "chk_TEST0001", CancellationToken.None);

        Assert.Equal("configuration", result.Failure!.Code);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("SumUpCall", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Logs_NeverContainTheKeysOrThePasscode()
    {
        var logger = new CapturingLogger();
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, "{}");
        handler.Reply(HttpStatusCode.Forbidden, """{"detail":"not allowed"}""");
        handler.Reply(HttpStatusCode.UnprocessableEntity, Fixture("settings-unsupported-firmware.json"));
        var client = Client(handler, logger);

        await client.SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);
        await client.RefundAsync("tx_TEST0001", CancellationToken.None);
        await client.SetMenuLockAsync(ReaderId, Passcode, CancellationToken.None);

        Assert.NotEmpty(logger.Entries);
        foreach (var entry in logger.Entries)
        {
            Assert.DoesNotContain(ApiKey, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(AffiliateKey, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Passcode, entry.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SumUpCallLines_CarryOnlyOperationStatusCodeAndDuration_NeverTheFreeText()
    {
        var logger = new CapturingLogger();
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.UnprocessableEntity, """{"code":"READER_OFFLINE","message":"card blocked SECRET-REASON"}""");
        handler.Reply(HttpStatusCode.OK, Fixture("status-online.json"));
        var client = Client(handler, logger);

        await client.GetCheckoutAsync(ReaderId, "chk_TEST0001", CancellationToken.None);
        await client.GetStatusAsync(ReaderId, CancellationToken.None);

        var calls = logger.Entries.Where(e => e.Message.StartsWith("SumUpCall ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.All(calls, call => Assert.Matches(@"^SumUpCall \w+ \d+ \S+ \d+$", call.Message));
        Assert.Equal(LogLevel.Warning, calls[0].Level);
        Assert.Equal(LogLevel.Information, calls[1].Level);
        Assert.All(logger.Entries.Where(e => e.Level >= LogLevel.Information), entry =>
        {
            Assert.DoesNotContain("SECRET-REASON", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("card blocked", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(ApiKey, entry.Message, StringComparison.Ordinal);
        });
    }

    // A 200 that does not match the expected shape used to vanish into "serviceUnavailable" without a trace (dev, Virtual Solo
    // status): the log now names the operation and the SHAPE of the answer (field names and JSON kinds), never a value.
    [Fact]
    public async Task UnreadableAnswer_LogsItsShape_WithoutValues()
    {
        var logger = new CapturingLogger();
        var handler = new ScriptedHandler();
        handler.Reply(HttpStatusCode.OK, """{"data":{"state":"SECRET-STATE","battery_level":"77","connection":{"kind":"SECRET-WIFI"}}}""");

        var result = await Client(handler, logger).GetStatusAsync(ReaderId, CancellationToken.None);

        Assert.Equal("serviceUnavailable", result.Failure!.Code);
        var line = Assert.Single(logger.Entries, e => e.Message.StartsWith("SumUpUnreadable ", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains("GetStatus", line.Message, StringComparison.Ordinal);
        Assert.Contains("data{state:String,battery_level:String,connection{kind:String}}", line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("77", line.Message, StringComparison.Ordinal);
    }

    private static CheckoutRequest Checkout() => new(4730, "KILIAN Kassa 1 #3f2c", "3f2c0000-0000-7000-8000-000000000001");

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SumUp", "Fixtures", name));

    private static SumUpClient Client(ScriptedHandler handler, CapturingLogger? logger = null)
    {
        var http = new HttpClient(handler) { BaseAddress = BaseUri };
        var options = Options.Create(new SumUpOptions
        {
            MerchantCode = MerchantCode,
            ApiKey = ApiKey,
            AffiliateAppId = "at.kittinger.kilian",
            AffiliateKey = AffiliateKey,
            BaseUrl = BaseUri.AbsoluteUri,
        });
        return new SumUpClient(http, options, logger ?? new CapturingLogger());
    }

    private sealed record SentRequest(HttpMethod Method, string Path, string? Authorization, string? Body);

    /// <summary>Replies with the scripted responses in order and records every request.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _replies = new();

        public List<SentRequest> Sent { get; } = [];

        public void Reply(HttpStatusCode status, string body) =>
            _replies.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

        public void Throw(Exception exception) => _replies.Enqueue(() => throw exception);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Sent.Add(new SentRequest(
                request.Method,
                request.RequestUri!.PathAndQuery,
                request.Headers.Authorization?.ToString(),
                string.IsNullOrEmpty(body) ? null : body));
            return _replies.Dequeue()();
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message);

    /// <summary>Keeps every formatted message, the Debug ones too, so the secret checks see everything.</summary>
    private sealed class CapturingLogger : ILogger<SumUpClient>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(new LogEntry(logLevel, formatter(state, exception) + (exception is null ? "" : " " + exception)));
    }
}
