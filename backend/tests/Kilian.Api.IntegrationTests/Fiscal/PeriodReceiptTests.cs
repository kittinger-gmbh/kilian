using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The monthly and yearly receipts (feature 012, T097; research R7, spec FR-037, Story 7): the closing of a month's last day records that month's receipt in its own transaction; the first
/// transaction of a later month records the months missing since <c>LastPeriodReceiptMonth</c> first, in order, December's as the yearly receipt; each has its automatic print row; a reopened
/// closing creates no duplicate. E2E host with the stand-in middleware and the clock set to the dates of the cases.
/// </summary>
public sealed class PeriodReceiptTests : IDisposable
{
    private const byte Monthly = 7;
    private const byte Yearly = 8;

    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly PrinterApi _printers;

    public PeriodReceiptTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private sealed record Setup(Guid RegisterId, Guid ArticleId);

    private async Task<Setup> SeedAsync(string lastMonth)
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastPeriodReceiptMonth = @m WHERE RegisterId = @r", ("@r", register.RegisterId), ("@m", DateTime.Parse(lastMonth)));
        return new Setup(register.RegisterId, await SaleApi.SeedArticleAsync(_factory, 20m));
    }

    private void At(string utc) => _factory.Time.SetUtcNow(DateTimeOffset.Parse(utc));

    private async Task SellAsync(Setup setup)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<HttpResponseMessage> CloseAsync(Setup setup)
    {
        var (balance, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        var last = await Scalar<int>(
            "SELECT ISNULL(MAX(t.Number), 0) FROM RegisterTransactions t JOIN RegisterDays d ON d.Id = t.DayId WHERE t.RegisterId = @r AND d.Status = 1",
            ("@r", setup.RegisterId));
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/closings", SaleApi.Content(new JsonObject { ["counted"] = balance, ["expectedLastNumber"] = last }));
    }

    private async Task<List<(byte Kind, int Number)>> PeriodReceipts(Guid registerId)
    {
        var rows = new List<(byte, int)>();
        var count = await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (7, 8)", ("@r", registerId));
        for (var i = 0; i < count; i++)
        {
            var n = i;
            rows.Add((
                await Scalar<byte>("SELECT Kind FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (7, 8) ORDER BY Number OFFSET @o ROWS FETCH NEXT 1 ROWS ONLY", ("@r", registerId), ("@o", n)),
                await Scalar<int>("SELECT Number FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (7, 8) ORDER BY Number OFFSET @o ROWS FETCH NEXT 1 ROWS ONLY", ("@r", registerId), ("@o", n))));
        }

        return rows;
    }

    private Task<string> LastMonth(Guid registerId) =>
        Scalar<string>("SELECT CONVERT(varchar(10), LastPeriodReceiptMonth, 23) FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", registerId));

    private async Task AssertRecordedLikeASale(Guid registerId)
    {
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (7, 8) AND (DayId IS NOT NULL OR Amount <> 0)", ("@r", registerId)));
        Assert.Equal(
            await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (7, 8)", ("@r", registerId)),
            await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts f JOIN RegisterTransactions t ON t.Id = f.TransactionId WHERE t.RegisterId = @r AND t.Kind IN (7, 8)", ("@r", registerId)));
        Assert.Equal(
            await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (7, 8)", ("@r", registerId)),
            await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints p JOIN RegisterTransactions t ON t.Id = p.TransactionId WHERE t.RegisterId = @r AND t.Kind IN (7, 8) AND p.Automatic = 1", ("@r", registerId)));
    }

    [Fact]
    public async Task TheClosingOnThe30thOfNovember_RecordsTheMonthlyReceiptForNovember_WithAPrintRow()
    {
        var setup = await SeedAsync("2027-10-01");
        At("2027-11-30T11:00:00Z");
        await SellAsync(setup);
        Assert.Empty(await PeriodReceipts(setup.RegisterId));

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var receipts = await PeriodReceipts(setup.RegisterId);
        Assert.Equal(Monthly, Assert.Single(receipts).Kind);
        Assert.Equal("2027-11-01", await LastMonth(setup.RegisterId));
        await AssertRecordedLikeASale(setup.RegisterId);
    }

    [Fact]
    public async Task AClosingOnAnOrdinaryDay_RecordsNoPeriodReceipt()
    {
        var setup = await SeedAsync("2027-10-01");
        At("2027-11-15T11:00:00Z");
        await SellAsync(setup);

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Empty(await PeriodReceipts(setup.RegisterId));
        Assert.Equal("2027-10-01", await LastMonth(setup.RegisterId));
    }

    [Fact]
    public async Task AReopenedClosing_ClosedAgainOnTheLastDay_RecordsNoSecondMonthlyReceipt()
    {
        var setup = await SeedAsync("2027-10-01");
        At("2027-11-30T11:00:00Z");
        await SellAsync(setup);
        using var first = await CloseAsync(setup);
        var closingId = JsonDocument.Parse(await first.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();
        using (var client = _factory.CreateClientAs(Caller.User))
        {
            using var reopened = await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/closings/{closingId}/reopen", content: null);
            Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        }

        using var second = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Single(await PeriodReceipts(setup.RegisterId));
    }

    [Fact]
    public async Task TheFirstSaleOn2DecemberWithoutAClosing_RecordsTheNovemberReceiptBeforeTheSale()
    {
        var setup = await SeedAsync("2027-10-01");
        At("2027-12-02T09:00:00Z");

        await SellAsync(setup);

        var receipt = Assert.Single(await PeriodReceipts(setup.RegisterId));
        Assert.Equal(Monthly, receipt.Kind);
        var saleNumber = await Scalar<int>("SELECT Number FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 1", ("@r", setup.RegisterId));
        Assert.True(receipt.Number < saleNumber, "The monthly receipt takes the number before the sale.");
        Assert.Equal("2027-11-01", await LastMonth(setup.RegisterId));
        await AssertRecordedLikeASale(setup.RegisterId);
    }

    [Fact]
    public async Task SeveralMissingMonths_AreRecordedInOrder_AndDecembersIsTheYearlyReceipt()
    {
        var setup = await SeedAsync("2027-10-01");
        At("2028-02-03T09:00:00Z");

        await SellAsync(setup);

        var receipts = await PeriodReceipts(setup.RegisterId);
        Assert.Equal([Monthly, Yearly, Monthly], receipts.Select(r => r.Kind).ToArray());
        Assert.Equal(receipts.Select(r => r.Number).Order().ToArray(), receipts.Select(r => r.Number).ToArray());
        Assert.Equal("2028-01-01", await LastMonth(setup.RegisterId));
        await AssertRecordedLikeASale(setup.RegisterId);
    }

    [Fact]
    public async Task TheClosingOn31December_RecordsTheYearlyReceipt()
    {
        var setup = await SeedAsync("2027-11-01");
        At("2027-12-31T11:00:00Z");
        await SellAsync(setup);

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(Yearly, Assert.Single(await PeriodReceipts(setup.RegisterId)).Kind);
        Assert.Equal("2027-12-01", await LastMonth(setup.RegisterId));
    }

    [Fact]
    public async Task ARefusedSale_LeavesNoPeriodReceiptBehind()
    {
        var setup = await SeedAsync("2027-10-01");
        At("2027-12-02T09:00:00Z");
        using var client = _factory.CreateClientAs(Caller.User);

        // An inactive article is refused after the gate; the transaction rolls back with the receipt it had recorded.
        await PosTestData.ExecuteAsync(_factory, "UPDATE Articles SET IsActive = 0 WHERE Id = @a", ("@a", setup.ArticleId));
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(await PeriodReceipts(setup.RegisterId));
        Assert.Equal("2027-10-01", await LastMonth(setup.RegisterId));
    }
}
