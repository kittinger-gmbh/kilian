using Kilian.Api.Fiscal;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>
/// <see cref="FiscalResponseParser"/> over the fiskaltrust response fixtures (feature 012, T047, research R5 and R6). Spike S1 (T118) recorded them
/// against the sandbox, except the device-failure, stop, Sammelbeleg and Ausfall-Nacherfassung cases, which stay provisional (fixtures README).
/// </summary>
public sealed class FiscalResponseParserTests
{
    /// <summary>The Kassen-ID of the recorded sandbox cashbox (<c>CashBoxIdentification</c> of the queue).</summary>
    private const string KassenId = "fiskaltrust2";

    /// <summary>The Kassen-ID the provisional fixtures carry.</summary>
    private const string ProvisionalKassenId = "KILIAN-TEST-1";

    private static FiscalResponse Parse(string fiscalCase, string? expected = KassenId, bool late = false) =>
        FiscalResponseParser.Parse(FiscalFixtures.Response(fiscalCase), expected, late);

    [Fact]
    public void Parse_Sale_ReadsIdentificationStateAndMoment()
    {
        var response = Parse("sale");

        Assert.Equal("ftE#12", response.ReceiptIdentification);
        Assert.Equal(KassenId, response.CashBoxIdentification);
        Assert.Equal(0x4154_2000_0000_0008L, response.State);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T22:23:28.1069303Z", System.Globalization.CultureInfo.InvariantCulture), response.ReceiptMoment);
        Assert.Equal(FiscalReceiptStatus.Signed, response.Status);
    }

    [Fact]
    public void Parse_Sale_ReadsTheQrItemAndTheCaption()
    {
        var response = Parse("sale");

        Assert.StartsWith("_R1-AT100_fiskaltrust2_ftE#12_2026-12-09T23:23:28_7,00_5,40_0,00_0,00_0,00_", response.QrData);
        Assert.Equal("www.fiskaltrust.at", response.QrCaption);
        // The sandbox adds three text items (decision, counter, sandbox marker); the parser keeps them in order.
        Assert.Equal(["Decision 37", "Counter Add", "S A N D B O X"], response.TextSignatures.Select(t => t.Caption));
    }

    [Fact]
    public void Parse_CertificateSerial_IsField11OfTheQrCode()
    {
        // The code has 13 fields behind the leading underscore (R1-AT1 is field 1, the five sums are fields 5 to 9).
        Assert.Equal("6f202b252965c9e2c91adf04b468f7d94a8c2d80", Parse("sale").CertificateSerial);
    }

    [Theory]
    [InlineData("monthly", "Monatsbeleg #1", "66.40")]
    [InlineData("yearly", "Jahresbeleg", "66.40")]
    [InlineData("null", "Ausfall-Nacherfassung", "von ftC#11 bis ft16#18")]
    [InlineData("stop", "Stopbeleg", "Stopbeleg")]
    [InlineData("null-sammelbeleg", "Sammelbeleg", "von ft10#14 bis ft10#16")]
    [InlineData("null-ausfall-nacherfassung", "Ausfall-Nacherfassung", "von ft10#14 bis ft14#20")]
    public void Parse_TextSignatures_AreKeptNextToTheQrItem(string fiscalCase, string caption, string data)
    {
        var response = Parse(fiscalCase, null);

        var text = Assert.Single(response.TextSignatures, t => t.Caption == caption);
        Assert.StartsWith(data, text.Data);
        Assert.NotNull(response.QrData);
    }

    [Fact]
    public void Parse_StartReceipt_HasNoQrItemOnlyTheDecisionText()
    {
        // Recorded: the sandbox start receipt carries no QR item, only "Decision 32" (the Kassen-ID is already there).
        var response = Parse("start");

        Assert.Null(response.QrData);
        Assert.Equal(["Decision 32"], response.TextSignatures.Select(t => t.Caption));
        Assert.Equal(FiscalReceiptStatus.Signed, response.Status);
        Assert.Equal(KassenId, response.CashBoxIdentification);
    }

    [Fact]
    public void Parse_TextSignatures_KeepTheirOrderAndNumericCases()
    {
        const string body = """
            {"ftCashBoxIdentification":"K","ftReceiptIdentification":"ft1#1","ftReceiptMoment":"2026-12-01T09:15:30Z","ftState":4707422694881099776,
             "ftSignatures":[
               {"ftSignatureFormat":1,"ftSignatureType":4707422694881099779,"Caption":"A","Data":"1"},
               {"ftSignatureFormat":3,"ftSignatureType":4707422694881099777,"Caption":"QR","Data":"_R1-AT1_K_ft1#1_2026-12-01T10:15:30_0,00_0,00_0,00_0,00_0,00_c_5F_p_s"},
               {"ftSignatureFormat":1,"ftSignatureType":4707422694881099779,"Caption":"B","Data":"2"},
               {"ftSignatureFormat":1,"ftSignatureType":4707422694881099779,"Caption":"C","Data":"3"}]}
            """;

        var response = FiscalResponseParser.Parse(body, "K", false);

        Assert.Equal(["A", "B", "C"], response.TextSignatures.Select(t => t.Caption));
        Assert.Equal(["1", "2", "3"], response.TextSignatures.Select(t => t.Data));
        Assert.Equal("QR", response.QrCaption);
    }

    [Theory]
    [InlineData("sale", FiscalReceiptStatus.Signed)]
    [InlineData("sale-card", FiscalReceiptStatus.Signed)]
    [InlineData("replay-200", FiscalReceiptStatus.Signed)]
    [InlineData("late-sale", FiscalReceiptStatus.Signed)]
    public void Parse_Status_FollowsTheDeviceFailedBit(string fiscalCase, FiscalReceiptStatus expected) =>
        Assert.Equal(expected, Parse(fiscalCase).Status);

    [Theory]
    [InlineData("device-failed-sale", FiscalReceiptStatus.DeviceFailed)]
    [InlineData("device-failed-null", FiscalReceiptStatus.DeviceFailed)]
    [InlineData("null-sammelbeleg", FiscalReceiptStatus.Signed)]
    public void Parse_Status_OfTheProvisionalCases(string fiscalCase, FiscalReceiptStatus expected) =>
        Assert.Equal(expected, Parse(fiscalCase, ProvisionalKassenId).Status);

    [Fact]
    public void Parse_DeviceFailed_KeepsTheFailureItemUnchanged()
    {
        var response = Parse("device-failed-sale", ProvisionalKassenId);

        Assert.Equal("Sicherheitseinrichtung ausgefallen", response.QrCaption);
        Assert.EndsWith("_U2ljaGVyaGVpdHNlaW5yaWNodHVuZyBhdXNnZWZhbGxlbg==", response.QrData);
        Assert.Equal(0x4154_2000_0000_0002L, response.State);
    }

    [Fact]
    public void Parse_LateRequest_IsSignedLate()
    {
        // Recorded: a late receipt answers 201 with ftState 0x...08, the same low bits as every other receipt of the sandbox queue, so the request's late flag decides.
        Assert.Equal(FiscalReceiptStatus.SignedLate, Parse("late-sale", late: true).Status);
        Assert.Equal(0x4154_2000_0000_0008L, Parse("late-sale", late: true).State);
    }

    [Fact]
    public void Parse_LateRequestAnsweredWithDeviceFailed_StaysDeviceFailed()
    {
        var body = FiscalFixtures.Response("device-failed-sale");

        Assert.Equal(FiscalReceiptStatus.DeviceFailed, FiscalResponseParser.Parse(body, ProvisionalKassenId, true).Status);
    }

    [Fact]
    public void Parse_LookupFound_IsTheStoredResponseOfTheOriginal() =>
        Assert.Equal(Parse("sale").ReceiptIdentification, Parse("lookup-found").ReceiptIdentification);

    [Fact]
    public void Parse_LookupNotFound_IsAProblemBodyWithoutFtState()
    {
        // Recorded (S1): an unknown reference answers HTTP 400 with a problem-details body ("Empty response from Middleware"), not an error state.
        var error = Assert.Throws<FiscalResponseException>(() => Parse("lookup-not-found"));

        Assert.Equal("invalidResponse", error.Code);
    }

    [Fact]
    public void Parse_ErrorState_IsRefused()
    {
        // Provisional shape (never seen from the sandbox): ftState 0x4154_2000_EEEE_EEEE with a message.
        const string body = """{"ftState":4707422698889735918,"ftStateData":{"Message":"No receipt found"}}""";

        var error = Assert.Throws<FiscalResponseException>(() => FiscalResponseParser.Parse(body, KassenId, false));

        Assert.Equal("errorState", error.Code);
        Assert.Contains("No receipt found", error.Message);
        Assert.True(FiscalResponseParser.IsErrorState(0x4154_2000_EEEE_EEEEL));
        Assert.False(FiscalResponseParser.IsErrorState(0x4154_2000_0000_0002L));
    }

    [Fact]
    public void Parse_MismatchingCashBoxIdentification_IsRefused()
    {
        var error = Assert.Throws<FiscalResponseException>(() => Parse("sale", "OTHER-1"));

        Assert.Equal("cashBoxMismatch", error.Code);
    }

    [Fact]
    public void Parse_UnknownCashBoxIdentification_IsAccepted() =>
        Assert.Equal(KassenId, Parse("sale", null).CashBoxIdentification);

    [Fact]
    public void Parse_BodyOver64Kb_IsRefused()
    {
        var body = FiscalFixtures.Response("sale").TrimEnd().TrimEnd('}') + ",\"pad\":\"" + new string('x', 64 * 1024) + "\"}";

        Assert.Equal("bodyTooLarge", Assert.Throws<FiscalResponseException>(() => FiscalResponseParser.Parse(body, KassenId, false)).Code);
    }

    [Fact]
    public void Parse_BodyOfExactly64Kb_IsAccepted()
    {
        var body = FiscalFixtures.Response("sale").TrimEnd().TrimEnd('}') + ",\"pad\":\"";
        body += new string('x', 64 * 1024 - System.Text.Encoding.UTF8.GetByteCount(body) - 2) + "\"}";
        Assert.Equal(64 * 1024, System.Text.Encoding.UTF8.GetByteCount(body));

        Assert.Equal("ftE#12", FiscalResponseParser.Parse(body, KassenId, false).ReceiptIdentification);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"ftCashBoxIdentification\":\"fiskaltrust2\",\"ftState\":1}")]
    public void Parse_UnusableBody_IsRefused(string body) =>
        Assert.Equal("invalidResponse", Assert.Throws<FiscalResponseException>(() => FiscalResponseParser.Parse(body, KassenId, false)).Code);

    [Fact]
    public void Parse_Conflict409Body_IsRefused() =>
        Assert.Throws<FiscalResponseException>(() => Parse("conflict-409"));
}
