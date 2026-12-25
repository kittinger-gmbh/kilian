using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Receipts;

/// <summary>
/// Prints on request (feature 012, T106; spec FR-004, FR-023, FR-027, FR-028; research R25): deposits and withdrawals are signed but not printed automatically (no <c>ReceiptPrints</c> row), "Beleg drucken"
/// prints their original and then a copy, an unprinted one stays <c>Pending</c> while the middleware is unreachable and is signed later without the late flag, a printed one follows the outage branch;
/// the rows of the review (<c>getRegisterOverview</c> with <c>group=receipts|cashMovements</c>) carry <c>print</c> for today and for a closed earlier day; <c>listSpecialReceipts</c> lists the kinds 5 to 9 for the
/// Admin only, newest first, 50 per page, filtered by date. E2E host with the stand-in middleware and connector.
/// </summary>
public sealed class PrintOnRequestTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: true);
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    public PrintOnRequestTests()
    {
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    // ------------------------------------------------------------------ helpers

    private sealed record Setup(Guid RegisterId, SeededPrinter Printer, Guid ArticleId);

    private async Task<Setup> SeedAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        return new Setup(register.RegisterId, printer, await SaleApi.SeedArticleAsync(_factory, 20m));
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    private FakeLabelConnector Connector() => _factory.Services.GetRequiredService<FakeLabelConnector>();

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    private async Task<Guid> SellAsync(Setup setup)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        var id = Guid.CreateVersion7();
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    /// <summary>A deposit or withdrawal; the register is given enough cash for a withdrawal.</summary>
    private async Task<Guid> MoveCashAsync(Setup setup, string kind)
    {
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 100m);
        var id = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = id.ToString(), ["kind"] = kind, ["amount"] = 5m, ["reason"] = "Wechselgeld" }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private async Task<HttpResponseMessage> PrintAsync(Guid registerId, Guid transactionId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"{SaleApi.TransactionUrl(registerId, transactionId)}/receipt-prints",
            SaleApi.Content(new JsonObject { ["printId"] = Guid.CreateVersion7().ToString() }));
    }

    private async Task<JsonElement> GetAsync(string url, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Read(response);
    }

    private static string OverviewUrl(Guid registerId, string group, string? date = null) =>
        $"/api/pos/registers/{registerId}/overview?group={group}{(date is null ? "" : $"&date={date}")}";

    // ------------------------------------------------------------------ deposits and withdrawals

    [Theory]
    [InlineData("deposit")]
    [InlineData("withdrawal")]
    public async Task ACashMovement_IsSigned_ButGetsNoReceiptPrintsRow_AndNothingIsPrinted(string kind)
    {
        var setup = await SeedAsync();

        var id = await MoveCashAsync(setup, kind);

        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 1", ("@t", id)) == 1);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", id)));
        await Task.Delay(700);
        Assert.Empty(Connector().ReceiptsOf(setup.Printer.Id));
    }

    [Theory]
    [InlineData("deposit")]
    [InlineData("withdrawal")]
    public async Task BelegDrucken_OnACashMovement_PrintsItsOriginal_ThenACopy(string kind)
    {
        var setup = await SeedAsync();
        var id = await MoveCashAsync(setup, kind);
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 1", ("@t", id)) == 1);

        using var first = await PrintAsync(setup.RegisterId, id);
        using var second = await PrintAsync(setup.RegisterId, id);

        var original = await Read(first);
        Assert.Equal("sent", original.GetProperty("outcome").GetString());
        Assert.Equal("original", original.GetProperty("variant").GetString());
        var copy = await Read(second);
        Assert.Equal("sent", copy.GetProperty("outcome").GetString());
        Assert.Equal("copy", copy.GetProperty("variant").GetString());
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0", ("@t", id)));
        Assert.Equal(2, Connector().ReceiptsOf(setup.Printer.Id).Count);
    }

    [Fact]
    public async Task AnUnprintedCashMovement_WithTheMiddlewareUnreachable_StaysPending_AndIsSignedLaterWithoutTheLateFlag()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");

        var id = await MoveCashAsync(setup, "deposit");
        await Task.Delay(4000);

        // Nothing was printed, so nothing was handed out unsigned: no outage mark, no outage, no print.
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 0 AND OutageReceiptAt IS NULL", ("@t", id)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", id)));

        await _fiscal.SetFakeFiscalCloudAsync("ok");
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 1 AND OutageReceiptAt IS NULL", ("@t", id)) == 1);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 2", ("@t", id)));
    }

    [Fact]
    public async Task APrintedCashMovement_WithTheMiddlewareUnreachable_FollowsTheOutageBranch_AndIsSignedLate()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var id = await MoveCashAsync(setup, "withdrawal");

        using var response = await PrintAsync(setup.RegisterId, id);

        var body = await Read(response);
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        Assert.Equal("outageOriginal", body.GetProperty("variant").GetString());
        Assert.True(body.GetProperty("fiscal").GetProperty("outageReceipt").GetBoolean());
        Assert.Equal(2, Assert.Single(Connector().ReceiptsOf(setup.Printer.Id)).Pages.Count);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r AND EndedAt IS NULL", ("@r", setup.RegisterId)));

        await _fiscal.SetFakeFiscalCloudAsync("ok");
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 2", ("@t", id)) == 1);
    }

    // ------------------------------------------------------------------ the review rows

    [Fact]
    public async Task TheOverviewRows_OfBothGroups_CarryPrint_ForToday()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var deposit = await MoveCashAsync(setup, "deposit");
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 1", ("@t", deposit)) == 1);
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Outcome = 1", ("@t", sale)) == 1);
        (await PrintAsync(setup.RegisterId, deposit)).Dispose();
        (await PrintAsync(setup.RegisterId, deposit)).Dispose();

        var receipts = (await GetAsync(OverviewUrl(setup.RegisterId, "receipts"))).GetProperty("transactions");
        var movements = (await GetAsync(OverviewUrl(setup.RegisterId, "cashMovements"))).GetProperty("transactions");

        var saleRow = Assert.Single(receipts.EnumerateArray());
        Assert.Equal(sale, saleRow.GetProperty("id").GetGuid());
        Assert.Equal("printed", saleRow.GetProperty("print").GetProperty("status").GetString());
        Assert.Equal(0, saleRow.GetProperty("print").GetProperty("copies").GetInt32());
        var movementRow = Assert.Single(movements.EnumerateArray());
        Assert.Equal("printed", movementRow.GetProperty("print").GetProperty("status").GetString());
        Assert.Equal(1, movementRow.GetProperty("print").GetProperty("copies").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, movementRow.GetProperty("print").GetProperty("lastAttemptAt").ValueKind);
    }

    [Fact]
    public async Task AnUnprintedCashMovementsRow_IsNotPrinted_WithoutALastAttempt()
    {
        var setup = await SeedAsync();
        await MoveCashAsync(setup, "deposit");

        var row = Assert.Single((await GetAsync(OverviewUrl(setup.RegisterId, "cashMovements"))).GetProperty("transactions").EnumerateArray());

        Assert.Equal("notPrinted", row.GetProperty("print").GetProperty("status").GetString());
        Assert.Equal(0, row.GetProperty("print").GetProperty("copies").GetInt32());
    }

    [Fact]
    public async Task TheOverviewRows_CarryPrint_ForAClosedEarlierDay()
    {
        var setup = await SeedAsync();
        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2027-03-10T10:00:00Z"));
        var sale = await SellAsync(setup);
        var deposit = await MoveCashAsync(setup, "deposit");
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Outcome = 1", ("@t", sale)) == 1);
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 1", ("@t", deposit)) == 1);
        (await PrintAsync(setup.RegisterId, deposit)).Dispose();
        var (balance, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        var last = await Scalar<int>("SELECT MAX(Number) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId));
        using (var client = _factory.CreateClientAs(Caller.User))
        {
            using var closed = await client.PostAsync(
                $"/api/pos/registers/{setup.RegisterId}/closings",
                SaleApi.Content(new JsonObject { ["counted"] = balance, ["expectedLastNumber"] = last }));
            Assert.Equal(HttpStatusCode.Created, closed.StatusCode);
        }

        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2027-03-12T10:00:00Z"));
        var receipts = (await GetAsync(OverviewUrl(setup.RegisterId, "receipts", "2027-03-10"))).GetProperty("transactions");
        var movements = (await GetAsync(OverviewUrl(setup.RegisterId, "cashMovements", "2027-03-10"))).GetProperty("transactions");

        Assert.Equal("printed", Assert.Single(receipts.EnumerateArray()).GetProperty("print").GetProperty("status").GetString());
        Assert.Equal("printed", Assert.Single(movements.EnumerateArray()).GetProperty("print").GetProperty("status").GetString());
    }

    // ------------------------------------------------------------------ listSpecialReceipts

    private sealed record Special(Guid Id, int Number, byte Kind);

    /// <summary>Special receipts of the kinds 5 to 9 written by SQL, one minute apart from <paramref name="first"/> on, with signed fiscal receipts.</summary>
    private async Task<List<Special>> SeedSpecialsAsync(Guid registerId, int count, DateTimeOffset first, int startNumber = 100, bool withStart = true)
    {
        var queue = await Scalar<Guid>("SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", registerId));
        var version = await FiscalTestData.EnsureCompanyProfileAsync(_factory);
        var rows = new List<Special>();
        for (var i = 0; i < count; i++)
        {
            // A register has one start receipt (unique index): the rest cycles through null, monthly and yearly (the stop receipt is unique too).
            var kind = withStart && i == 0 ? (byte)5 : (byte)(6 + (i - (withStart ? 1 : 0)) % 3);
            var number = startNumber + i;
            var id = await FiscalTestData.InsertTransactionAsync(_factory, registerId, number, kind, dayId: null, amount: 0m);
            await FiscalTestData.SeedFiscalReceiptAsync(_factory, id, registerId, queue, version, number, status: 1, receiptIdentification: $"ft{number:x}#{number}");
            await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterTransactions SET RecordedAt = @t WHERE Id = @id", ("@id", id), ("@t", first.AddMinutes(i)));
            rows.Add(new Special(id, number, kind));
        }

        return rows;
    }

    private static string SpecialsUrl(Guid registerId, string query = "") => $"/api/registers/{registerId}/fiscal/special-receipts{query}";

    [Fact]
    public async Task ListSpecialReceipts_IsForTheAdminOnly()
    {
        var setup = await SeedAsync();
        using var user = _factory.CreateClientAs(Caller.User);
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var noRole = _factory.CreateClientAs(Caller.NoRole);
        using var anonymous = _factory.CreateClientAs(Caller.Anonymous);

        using var asUser = await user.GetAsync(SpecialsUrl(setup.RegisterId));
        using var asAdmin = await admin.GetAsync(SpecialsUrl(setup.RegisterId));
        using var asNoRole = await noRole.GetAsync(SpecialsUrl(setup.RegisterId));
        using var asAnonymous = await anonymous.GetAsync(SpecialsUrl(setup.RegisterId));
        using var unknown = await admin.GetAsync(SpecialsUrl(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);
        Assert.Equal(HttpStatusCode.OK, asAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asNoRole.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task ListSpecialReceipts_ListsOnlyTheKinds5To9_NewestFirst_WithFiscalAndPrintStatus_AndNotTheSales()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        var specials = await SeedSpecialsAsync(setup.RegisterId, 5, DateTimeOffset.UtcNow.AddHours(-1));
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO ReceiptPrints (Id, TransactionId, Variant, PrinterId, PrinterName, Automatic, Outcome) VALUES (@id, @t, 1, @p, N'Bondrucker', 1, 1)",
            ("@id", Guid.NewGuid()), ("@t", specials[0].Id), ("@p", setup.Printer.Id));

        var page = await GetAsync(SpecialsUrl(setup.RegisterId), Caller.Admin);

        Assert.Equal(5, page.GetProperty("total").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(specials.OrderByDescending(s => s.Number).Select(s => s.Id), items.Select(i => i.GetProperty("transactionId").GetGuid()));
        Assert.Equal(new[] { "null", "yearly", "monthly", "null", "start" }, items.Select(i => i.GetProperty("kind").GetString()!).ToArray());
        Assert.All(items, item => Assert.Equal("signed", item.GetProperty("fiscal").GetProperty("status").GetString()));
        Assert.Equal("printed", items[^1].GetProperty("print").GetProperty("status").GetString());
        Assert.Equal("notPrinted", items[0].GetProperty("print").GetProperty("status").GetString());
        Assert.Equal(specials[^1].Number, items[0].GetProperty("number").GetInt32());
        Assert.StartsWith("ft", items[0].GetProperty("fiscal").GetProperty("receiptNumber").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListSpecialReceipts_PagesBy50_AndFiltersByDate()
    {
        var setup = await SeedAsync();
        var first = DateTimeOffset.Parse("2027-05-01T08:00:00Z");
        await SeedSpecialsAsync(setup.RegisterId, 55, first);
        var lateOnes = await SeedSpecialsAsync(setup.RegisterId, 3, DateTimeOffset.Parse("2027-06-15T08:00:00Z"), startNumber: 500, withStart: false);

        var page1 = await GetAsync(SpecialsUrl(setup.RegisterId), Caller.Admin);
        var page2 = await GetAsync(SpecialsUrl(setup.RegisterId, "?page=2"), Caller.Admin);
        var june = await GetAsync(SpecialsUrl(setup.RegisterId, "?from=2027-06-15&to=2027-06-15"), Caller.Admin);
        var may = await GetAsync(SpecialsUrl(setup.RegisterId, "?from=2027-05-01&to=2027-05-01"), Caller.Admin);
        var none = await GetAsync(SpecialsUrl(setup.RegisterId, "?from=2027-07-01"), Caller.Admin);

        Assert.Equal(58, page1.GetProperty("total").GetInt32());
        Assert.Equal(50, page1.GetProperty("items").GetArrayLength());
        Assert.Equal(8, page2.GetProperty("items").GetArrayLength());
        Assert.Equal(lateOnes.Count, june.GetProperty("total").GetInt32());
        Assert.Equal(55, may.GetProperty("total").GetInt32());
        Assert.Equal(0, none.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("?from=2027-13-01")]
    [InlineData("?to=gestern")]
    [InlineData("?from=2027-06-02&to=2027-06-01")]
    [InlineData("?page=0")]
    public async Task ListSpecialReceipts_RefusesBadFilters_With400(string query)
    {
        var setup = await SeedAsync();
        using var admin = _factory.CreateClientAs(Caller.Admin);

        using var response = await admin.GetAsync(SpecialsUrl(setup.RegisterId, query));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TheReviewsReceiptsGroup_StillListsOnlySalesAndCancellations()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        await SeedSpecialsAsync(setup.RegisterId, 5, DateTimeOffset.UtcNow);

        var receipts = (await GetAsync(OverviewUrl(setup.RegisterId, "receipts"))).GetProperty("transactions");

        Assert.Equal(sale, Assert.Single(receipts.EnumerateArray()).GetProperty("id").GetGuid());
    }
}
