using Kilian.Api.SumUp;

namespace Kilian.Api.UnitTests.SumUp;

/// <summary>Every row of contracts/sumup.md#error-mapping (T008, research R11).</summary>
public sealed class SumUpErrorTests
{
    private const string Offline = """{"errors":[{"code":"READER_OFFLINE","message":"reader is offline"}]}""";
    private const string OfflineProblem = """{"type":"https://developer.sumup.com/problem/reader-offline","title":"Reader offline","status":422}""";
    private const string Busy = """{"errors":[{"code":"READER_BUSY","message":"reader is busy"}]}""";
    private const string Secret = """{"detail":"secret merchant detail that must not reach KILIAN users"}""";

    [Theory]
    [InlineData(SumUpOperation.PairReader, 404, "pairingCodeInvalid")]
    [InlineData(SumUpOperation.PairReader, 409, "pairingCodeInvalid")]
    [InlineData(SumUpOperation.PairReader, 400, "pairingCodeInvalid")]
    [InlineData(SumUpOperation.CreateCheckout, 422, "terminalOffline")]
    [InlineData(SumUpOperation.Terminate, 422, "terminalOffline")]
    [InlineData(SumUpOperation.SetMenuLock, 422, "terminalOffline")]
    public void ReaderOffline_AndPairingCodeRefusals(SumUpOperation operation, int status, string expected)
    {
        var body = operation == SumUpOperation.PairReader ? Secret : Offline;

        Assert.Equal(expected, SumUpError.Map(operation, status, body).Code);
    }

    // The documented legacy shape of the reader endpoints (developer.sumup.com/api/readers, 2026-11-29): an `errors` OBJECT with
    // `type` and `detail`; dev answered SetMenuLock with this shape and the code was not recognised.
    [Theory]
    [InlineData(SumUpOperation.CreateCheckout, """{"errors":{"detail":"The device is offline.","type":"READER_OFFLINE"}}""", "terminalOffline")]
    [InlineData(SumUpOperation.SetMenuLock, """{"errors":{"detail":"The device is offline.","type":"READER_OFFLINE"}}""", "terminalOffline")]
    [InlineData(SumUpOperation.Terminate, """{"errors":{"detail":"The device is offline.","type":"READER_OFFLINE"}}""", "terminalOffline")]
    [InlineData(SumUpOperation.CreateCheckout, """{"errors":{"detail":"There is a pending checkout for the device.","type":"READER_BUSY"}}""", "terminalBusy")]
    [InlineData(SumUpOperation.CreateCheckout, """{"errors":{"detail":"Payment method not allowed.","type":"PAYMENT_METHOD_NOT_ALLOWED"}}""", "configuration")]
    [InlineData(SumUpOperation.SetMenuLock, """{"errors":{"detail":"too old","type":"UNSUPPORTED_FIRMWARE_VERSION"}}""", "unsupportedFirmware")]
    public void LegacyErrorsObject_IsRecognised(SumUpOperation operation, string body, string expected) =>
        Assert.Equal(expected, SumUpError.Map(operation, 422, body).Code);

    [Fact]
    public void ProblemTitleReaderOffline_WithStatus422_IsTerminalOffline() =>
        Assert.Equal("terminalOffline", SumUpError.Map(SumUpOperation.SetMenuLock, 422,
            """{"detail":"The device is offline.","status":422,"title":"Reader Offline","type":"https://developer.sumup.com/problem/reader-offline"}""").Code);

    // SumUp documents the 422 of the settings endpoint as invalid settings, offline, unsupported model or firmware, or "could not
    // apply the update", with READER_OFFLINE as the only code. Any other 422 is a refusal by the reader, not an outage.
    [Fact]
    public void MenuLockUnknown422_IsActionFailed() =>
        Assert.Equal("actionFailed", SumUpError.Map(SumUpOperation.SetMenuLock, 422,
            """{"errors":{"detail":"The reader could not apply the update.","type":"SOMETHING_SUMUP_DID_NOT_DOCUMENT"}}""").Code);

    [Fact]
    public void Describe_NamesTheSumUpCode_ForTheLog() =>
        Assert.Equal("READER_BUSY", SumUpError.Describe("""{"errors":{"detail":"x","type":"READER_BUSY"}}"""));

    [Fact]
    public void ProblemTypeReaderOffline_IsTerminalOffline() =>
        Assert.Equal("terminalOffline", SumUpError.Map(SumUpOperation.Terminate, 422, OfflineProblem).Code);

    [Theory]
    [InlineData(SumUpOperation.CreateCheckout, 409)]
    [InlineData(SumUpOperation.CreateCheckout, 422)]
    public void ReaderBusy_IsTerminalBusy(SumUpOperation operation, int status) =>
        Assert.Equal("terminalBusy", SumUpError.Map(operation, status, Busy).Code);

    [Theory]
    [InlineData("PAYMENT_METHOD_NOT_ALLOWED")]
    [InlineData("INVALID_AFFILIATE_KEY")]
    public void PaymentMethodAndAffiliateKey_AreConfiguration(string code)
    {
        var body = $$"""{"errors":[{"code":"{{code}}"}]}""";

        Assert.Equal("configuration", SumUpError.Map(SumUpOperation.CreateCheckout, 422, body).Code);
    }

    [Theory]
    [InlineData("UNSUPPORTED_FIRMWARE_VERSION", "unsupportedFirmware")]
    [InlineData("UNSUPPORTED_DEVICE_MODEL", "unsupportedModel")]
    [InlineData("READER_ACTION_FAILED", "actionFailed")]
    public void MenuLockRefusals_MapToTheirCodes(string sumUpCode, string expected)
    {
        var body = $$"""{"errors":[{"code":"{{sumUpCode}}"}]}""";

        Assert.Equal(expected, SumUpError.Map(SumUpOperation.SetMenuLock, 422, body).Code);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    public void MenuLockServerError_IsServiceUnavailable(int status) =>
        Assert.Equal("serviceUnavailable", SumUpError.Map(SumUpOperation.SetMenuLock, status, "").Code);

    [Fact]
    public void MenuLockReaderOffline422_IsTerminalOffline() =>
        Assert.Equal("terminalOffline", SumUpError.Map(SumUpOperation.SetMenuLock, 422, """{"errors":[{"code":"READER_OFFLINE"}]}""").Code);

    [Fact]
    public void ReaderActionTimeout_IsTimeout() =>
        Assert.Equal("timeout", SumUpError.Map(SumUpOperation.SetMenuLock, 504, """{"errors":[{"code":"READER_ACTION_TIMEOUT"}]}""").Code);

    [Theory]
    [InlineData(SumUpOperation.GetStatus)]
    [InlineData(SumUpOperation.SetMenuLock)]
    [InlineData(SumUpOperation.Terminate)]
    public void ReaderNotFound_IsTerminalOfflineAndUnpaired(SumUpOperation operation)
    {
        var failure = SumUpError.Map(operation, 404, Secret);

        Assert.Equal("terminalOffline", failure.Code);
        Assert.True(failure.Unpaired);
    }

    [Fact]
    public void OnlyAReaderNotFound_SetsUnpaired()
    {
        Assert.False(SumUpError.Map(SumUpOperation.CreateCheckout, 422, Offline).Unpaired);
        Assert.False(SumUpError.Map(SumUpOperation.PairReader, 404, null).Unpaired);
    }

    [Fact]
    public void RefundForbidden_IsRefundNotAllowed() =>
        Assert.Equal("refundNotAllowed", SumUpError.Map(SumUpOperation.Refund, 403, Secret).Code);

    [Fact]
    public void RefundConflict_IsNotRefundable() =>
        Assert.Equal("notRefundable", SumUpError.Map(SumUpOperation.Refund, 409, Secret).Code);

    [Theory]
    [InlineData(SumUpOperation.GetCheckout, 401)]
    [InlineData(SumUpOperation.CreateCheckout, 403)]
    [InlineData(SumUpOperation.GetStatus, 401)]
    public void OtherUnauthorizedOrForbidden_AreConfiguration(SumUpOperation operation, int status) =>
        Assert.Equal("configuration", SumUpError.Map(operation, status, Secret).Code);

    [Theory]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    public void RateLimitAndServerErrors_AreServiceUnavailable(int status) =>
        Assert.Equal("serviceUnavailable", SumUpError.Map(SumUpOperation.GetStatus, status, Secret).Code);

    [Fact]
    public void UnparsableBody_IsServiceUnavailable() =>
        Assert.Equal("serviceUnavailable", SumUpError.Map(SumUpOperation.CreateCheckout, 422, "<html>not json").Code);

    [Fact]
    public void MissingBody_IsServiceUnavailable() =>
        Assert.Equal("serviceUnavailable", SumUpError.Map(SumUpOperation.GetCheckout, 418, null).Code);

    [Fact]
    public void MappedFailure_NeverCarriesSumUpText()
    {
        var failure = SumUpError.Map(SumUpOperation.Refund, 403, Secret);

        Assert.DoesNotContain("secret", failure.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("merchant", failure.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
