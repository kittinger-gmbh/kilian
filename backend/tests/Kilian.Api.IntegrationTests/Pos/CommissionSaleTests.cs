using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;
using Kilian.Api.SumUp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Sales with commission articles (feature 017, T036; FR-015, FR-029, FR-041, research R5, R7, R8): a commission article may be on several
/// lines, its sale movement has one line per article with the summed count and no stock ledger row, and a line on a Verrechnungskonto has
/// no tax rate and no tax total. Cash, card, split payment and cancellation.
/// Such a sale is stored, signed (VATRate 0 with the charge item case of research R13, T066) and printed like any other.
/// </summary>
public sealed class CommissionSaleTests : IDisposable
{
    private static int _proceedsNumber = 4600;
    private static int _clearingNumber = 3100;

    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CommissionSaleTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private sealed record Line(Guid ArticleId, decimal Count, decimal LineTotal, decimal? TaxRate, Guid? TaxRateId, Guid AccountId);

    private sealed record MovementLine(Guid ArticleId, short Position, decimal Quantity);

    private async Task<Guid> ProceedsAccountAsync(decimal percent) =>
        await PosTestData.SeedProceedsAccountAsync(
            _factory, (short)Interlocked.Increment(ref _proceedsNumber), await PosTestData.SeedTaxRateAsync(_factory, percent));

    private Task<Guid> ClearingAccountAsync() =>
        PosTestData.SeedClearingAccountAsync(_factory, (short)Interlocked.Increment(ref _clearingNumber));

    private async Task<(Guid Category, Guid Article)> CommissionAsync(Guid accountId, string prefix = "Karten")
    {
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, accountId);
        return (category, await PosTestData.SeedCommissionArticleAsync(_factory, category, SaleApi.UniqueName(prefix)));
    }

    private async Task<JsonElement> SellAsync(Guid registerId, params JsonObject[] lines)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, registerId, SaleApi.Sale(Guid.CreateVersion7(), lines));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static JsonObject StartBody(decimal cashPart, decimal? given, params JsonObject[] lines)
    {
        var body = new JsonObject
        {
            ["sale"] = new JsonObject
            {
                ["id"] = Guid.CreateVersion7().ToString(),
                ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
            },
            ["cashPart"] = JsonValue.Create(cashPart),
        };
        if (given is { } handedOver)
        {
            body["given"] = JsonValue.Create(handedOver);
        }

        return body;
    }

    private async Task StartAsync(Guid registerId, JsonObject body)
    {
        using var response = await _api.StartAsync(registerId, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {text}");
    }

    private async Task<JsonElement> SettleAsync(Guid registerId)
    {
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (payment, _) = await _api.PollAsync(registerId);
        Assert.Equal("succeeded", payment.GetProperty("status").GetString());
        return payment.GetProperty("sale");
    }

    private async Task<HttpResponseMessage> CancelAsync(Guid registerId, Guid saleId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"/api/pos/registers/{registerId}/transactions/{saleId}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));
    }

    private async Task<JsonElement> CancelOkAsync(Guid registerId, Guid saleId)
    {
        using var response = await CancelAsync(registerId, saleId);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private async Task<List<T>> QueryAsync<T>(string sql, Guid transactionId, Func<SqlDataReader, T> read)
    {
        var rows = new List<T>();
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@t", transactionId);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    private Task<List<Line>> LinesAsync(Guid transactionId) => QueryAsync(
        "SELECT ArticleId, [Count], LineTotal, TaxRate, TaxRateId, AccountId FROM RegisterSaleLines WHERE TransactionId = @t ORDER BY Position",
        transactionId,
        r => new Line(
            r.GetGuid(0), r.GetDecimal(1), r.GetDecimal(2), r.IsDBNull(3) ? null : r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetGuid(4), r.GetGuid(5)));

    private Task<List<MovementLine>> MovementLinesAsync(Guid transactionId) => QueryAsync(
        "SELECT l.ArticleId, l.Position, l.Quantity FROM StockMovementLines l JOIN RegisterTransactions t ON t.StockMovementId = l.MovementId " +
        "WHERE t.Id = @t ORDER BY l.Position",
        transactionId,
        r => new MovementLine(r.GetGuid(0), r.GetInt16(1), r.GetDecimal(2)));

    private Task<int> LedgerRowsAsync(Guid articleId) =>
        PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM StockEntries WHERE ArticleId = @a", ("@a", articleId));

    private Task<int> LocationStockRowsAsync(Guid articleId) =>
        PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM ArticleLocationStock WHERE ArticleId = @a", ("@a", articleId));

    private Task<int> CountAsync(string table, Guid transactionId) =>
        PosTestData.ScalarAsync<int>(_factory, $"SELECT COUNT(*) FROM {table} WHERE TransactionId = @t", ("@t", transactionId));

    private async Task AssertNoStockAsync(Guid articleId)
    {
        Assert.Equal(0, await LedgerRowsAsync(articleId));
        Assert.Equal(0, await LocationStockRowsAsync(articleId));
    }

    private static Guid Id(JsonElement transaction) => transaction.GetProperty("id").GetGuid();

    // ---- the same article on several lines

    [Theory]
    [InlineData("3.50", "5.00", "8.50")]
    [InlineData("3.50", "3.50", "7.00")]
    public async Task Cash_TheSameCommissionArticleTwice_IsAccepted_WithOneMovementLine_AndNoStock(string first, string second, string total)
    {
        var (firstPrice, secondPrice) = (decimal.Parse(first, CultureInfo.InvariantCulture), decimal.Parse(second, CultureInfo.InvariantCulture));
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var account = await ProceedsAccountAsync(20m);
        var (_, card) = await CommissionAsync(account);

        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(card, 1m, firstPrice), SaleApi.Line(card, 1m, secondPrice));

        Assert.Equal(decimal.Parse(total, CultureInfo.InvariantCulture), sale.GetProperty("total").GetDecimal());
        var lines = await LinesAsync(Id(sale));
        Assert.Equal([firstPrice, secondPrice], lines.Select(l => l.LineTotal));
        Assert.All(lines, l => Assert.Equal((card, 20m, account), (l.ArticleId, l.TaxRate, l.AccountId)));
        Assert.Equal([new MovementLine(card, 0, 2m)], await MovementLinesAsync(Id(sale)));
        var tax = Assert.Single(await PosTestData.TaxTotalsAsync(_factory, Id(sale)));
        Assert.Equal(firstPrice + secondPrice, tax.Gross);
        // FR-032: an entered price is not stored on the article.
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM Articles WHERE Id = @a AND SellingPrice IS NULL", ("@a", card)));
        await AssertNoStockAsync(card);
    }

    [Fact]
    public async Task Cash_AMixedBasket_WritesStockForTheNormalArticleOnly()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var (_, card) = await CommissionAsync(await ProceedsAccountAsync(10m));

        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(card, 1m, 3.50m), SaleApi.Line(candle, 2m, 9.90m), SaleApi.Line(card, 3m, 5.00m));

        Assert.Equal([new MovementLine(card, 0, 4m), new MovementLine(candle, 1, 2m)], await MovementLinesAsync(Id(sale)));
        Assert.Equal(-2m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
        await AssertNoStockAsync(card);
    }

    [Fact]
    public async Task Cash_ASaleAndAReturnOfACommissionArticle_KeepAMovementLineWithZero_AlsoWhenCancelled()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var (_, card) = await CommissionAsync(await ProceedsAccountAsync(20m));

        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(card, 1m, 5.00m), SaleApi.Line(card, -1m, 3.00m));

        Assert.Equal([new MovementLine(card, 0, 0m)], await MovementLinesAsync(Id(sale)));
        using var client = _factory.CreateClientAs(Caller.User);
        var movementId = await PosTestData.ScalarAsync<Guid>(_factory, "SELECT StockMovementId FROM RegisterTransactions WHERE Id = @t", ("@t", Id(sale)));
        using var movement = await client.GetAsync($"/api/stock-movements/{movementId}");
        Assert.Equal(HttpStatusCode.OK, movement.StatusCode);
        Assert.Equal(0m, Assert.Single((await ArticleApi.ReadJson(movement)).GetProperty("lines").EnumerateArray()).GetProperty("quantity").GetDecimal());
        using var list = await client.GetAsync("/api/stock-movements?type=sale");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var cancellation = await CancelOkAsync(setup.RegisterId, Id(sale));

        Assert.Equal([new MovementLine(card, 0, 0m)], await MovementLinesAsync(Id(cancellation)));
        await AssertNoStockAsync(card);
    }

    [Fact]
    public async Task Cash_TheSameNormalArticleTwice_IsStillRefused_AndNothingIsStored()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var (_, card) = await CommissionAsync(await ProceedsAccountAsync(20m));
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(
            Guid.CreateVersion7(), SaleApi.Line(card, 1m, 3.50m), SaleApi.Line(candle, 1m, 9.90m), SaleApi.Line(candle, 1m, 8.00m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ArticleApi.ReadJson(response)).GetProperty("errors");
        Assert.Equal("duplicateArticle", Assert.Single(errors.GetProperty("lines").EnumerateArray()).GetString());
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(0, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Cancellation_OfACommissionSale_NegatesTheSummedMovementLine_AndWritesNoStock()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var account = await ProceedsAccountAsync(20m);
        var (_, card) = await CommissionAsync(account);
        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(card, 1m, 3.50m), SaleApi.Line(candle, 1m, 9.90m), SaleApi.Line(card, 2m, 5.00m));

        var cancellation = await CancelOkAsync(setup.RegisterId, Id(sale));

        Assert.Equal([new MovementLine(card, 0, -3m), new MovementLine(candle, 1, -1m)], await MovementLinesAsync(Id(cancellation)));
        var lines = await LinesAsync(Id(cancellation));
        Assert.Equal([-3.50m, -9.90m, -10.00m], lines.Select(l => l.LineTotal));
        Assert.All(lines, l => Assert.Equal(20m, l.TaxRate));
        Assert.Equal(-23.40m, Assert.Single(await PosTestData.TaxTotalsAsync(_factory, Id(cancellation))).Gross);
        Assert.Equal(0m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
        await AssertNoStockAsync(card);
    }

    // ---- card and split payment

    [Theory]
    [InlineData("0", "card", "8.50")]
    [InlineData("3.00", "cashAndCard", "5.50")]
    public async Task CardAndSplit_TheSameCommissionArticleTwice_IsRecorded_WithoutStock_AndCancelled(string cash, string method, string onCard)
    {
        var cashPart = decimal.Parse(cash, CultureInfo.InvariantCulture);
        var setup = await _api.SeedAsync();
        var (_, card) = await CommissionAsync(await ProceedsAccountAsync(20m));
        await StartAsync(setup.RegisterId, StartBody(cashPart, null, SaleApi.Line(card, 1m, 3.50m), SaleApi.Line(card, 1m, 5.00m)));

        var sale = await SettleAsync(setup.RegisterId);

        Assert.Equal(method, sale.GetProperty("paymentMethod").GetString());
        Assert.Equal(decimal.Parse(onCard, CultureInfo.InvariantCulture), sale.GetProperty("cardAmount").GetDecimal());
        Assert.Equal(2, (await LinesAsync(Id(sale))).Count);
        Assert.Equal([new MovementLine(card, 0, 2m)], await MovementLinesAsync(Id(sale)));
        Assert.Equal(8.50m, Assert.Single(await PosTestData.TaxTotalsAsync(_factory, Id(sale))).Gross);
        await AssertNoStockAsync(card);

        var cancellation = await CancelOkAsync(setup.RegisterId, Id(sale));

        Assert.Equal([new MovementLine(card, 0, -2m)], await MovementLinesAsync(Id(cancellation)));
        await AssertNoStockAsync(card);
    }

    [Fact]
    public async Task CardStart_TheSameNormalArticleTwice_IsRefusedBeforeAnythingIsSentToTheTerminal()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId, StartBody(0m, null, SaleApi.Line(setup.ArticleId, 1m, 9.90m), SaleApi.Line(setup.ArticleId, 1m, 8.00m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ArticleApi.ReadJson(response)).GetProperty("errors");
        Assert.Equal("duplicateArticle", Assert.Single(errors.GetProperty("sale.lines").EnumerateArray()).GetString());
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.CreateCheckout));
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("-1", "0")]
    public async Task SettledCardPayment_IsNeverRefusedForARepeatedNormalArticle(string secondCount, string sum)
    {
        // A commission article cannot become a normal one (FR-008); only a change behind the application's back gets here. The money is taken.
        var setup = await _api.SeedAsync();
        var account = await ProceedsAccountAsync(20m);
        var (_, card) = await CommissionAsync(account);
        var second = decimal.Parse(secondCount, CultureInfo.InvariantCulture);
        await StartAsync(setup.RegisterId, StartBody(0m, null, SaleApi.Line(card, 1m, 5.00m), SaleApi.Line(card, second, 3.00m)));
        var normal = await PosTestData.ScalarAsync<Guid>(_factory, "SELECT CategoryId FROM Articles WHERE Id = @a", ("@a", setup.ArticleId));
        await PosTestData.ExecuteAsync(_factory, "UPDATE Articles SET CategoryId = @c, BuyingPrice = 1, SellingPrice = 5 WHERE Id = @a", ("@c", normal), ("@a", card));

        var sale = await SettleAsync(setup.RegisterId);

        var quantity = decimal.Parse(sum, CultureInfo.InvariantCulture);
        Assert.Equal([new MovementLine(card, 0, quantity)], await MovementLinesAsync(Id(sale)));
        Assert.Equal(-quantity, await PosTestData.StockOfAsync(_factory, card, setup.LocationId));
    }

    // ---- Verrechnungskonto: stored and signed (FR-041, FR-044)

    private async Task<List<(decimal Amount, decimal VatRate, long Case)>> ChargeItemsAsync(Guid transactionId)
    {
        var body = await PosTestData.ScalarAsync<string>(_factory, "SELECT Body FROM FiscalRequests WHERE OperationId = @t", ("@t", transactionId));
        return JsonNode.Parse(body)!["cbChargeItems"]!.AsArray()
            .Select(i => ((decimal)i!["Amount"]!, (decimal)i["VATRate"]!, (long)i["ftChargeItemCase"]!))
            .ToList();
    }

    private async Task AssertSignedAsync(Guid transactionId)
    {
        Assert.Equal(1, await CountAsync("FiscalReceipts", transactionId));
        Assert.Equal(1, await CountAsync("FiscalRequests", transactionId));
    }

    private const long ClearingCase = 0x4154_2000_0000_0067;
    private const long NormalCase = 0x4154_2000_0000_0013;
    private const long VoidFlag = 0x0001L << 16;

    [Fact]
    public async Task Cash_AMixedBasketWithAVerrechnungskontoLine_IsStoredAndSigned_AlsoItsCancellation()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var clearing = await ClearingAccountAsync();
        var (_, card) = await CommissionAsync(clearing);

        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(candle, 1m, 12.00m), SaleApi.Line(card, 1m, 5.00m));

        Assert.Equal(17.00m, sale.GetProperty("total").GetDecimal());
        var line = (await LinesAsync(Id(sale)))[1];
        Assert.Equal((5.00m, (decimal?)null, (Guid?)null, clearing), (line.LineTotal, line.TaxRate, line.TaxRateId, line.AccountId));
        var tax = Assert.Single(await PosTestData.TaxTotalsAsync(_factory, Id(sale)));
        Assert.Equal((20m, 12.00m), (tax.TaxRate, tax.Gross));
        Assert.Equal((17.00m, 1, 17.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        await AssertSignedAsync(Id(sale));
        Assert.Equal([(12.00m, 20m, NormalCase), (5.00m, 0m, ClearingCase)], await ChargeItemsAsync(Id(sale)));

        var cancellation = await CancelOkAsync(setup.RegisterId, Id(sale));

        await AssertSignedAsync(Id(cancellation));
        Assert.Equal([(-12.00m, 20m, NormalCase | VoidFlag), (-5.00m, 0m, ClearingCase | VoidFlag)], await ChargeItemsAsync(Id(cancellation)));
        Assert.All(await LinesAsync(Id(cancellation)), l => Assert.Equal(l.ArticleId == card ? null : 20m, l.TaxRate));
        Assert.Equal((0.00m, 2, 0.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Theory]
    [InlineData("0", "card")]
    [InlineData("3.00", "cashAndCard")]
    public async Task CardAndSplit_WithAVerrechnungskontoLine_IsStoredAndSigned_AlsoItsCancellation(string cash, string method)
    {
        var cashPart = decimal.Parse(cash, CultureInfo.InvariantCulture);
        var setup = await _api.SeedAsync();
        var (_, card) = await CommissionAsync(await ClearingAccountAsync());
        await StartAsync(setup.RegisterId, StartBody(cashPart, null, SaleApi.Line(setup.ArticleId, 1m, 12.00m), SaleApi.Line(card, 1m, 5.00m)));

        var sale = await SettleAsync(setup.RegisterId);

        Assert.Equal(method, sale.GetProperty("paymentMethod").GetString());
        Assert.Equal(17.00m, sale.GetProperty("total").GetDecimal());
        await AssertSignedAsync(Id(sale));
        Assert.Equal([(12.00m, 20m, NormalCase), (5.00m, 0m, ClearingCase)], await ChargeItemsAsync(Id(sale)));
        Assert.Equal((cashPart, 1, 17.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));

        var cancellation = await CancelOkAsync(setup.RegisterId, Id(sale));

        await AssertSignedAsync(Id(cancellation));
        Assert.Equal([(-12.00m, 20m, NormalCase | VoidFlag), (-5.00m, 0m, ClearingCase | VoidFlag)], await ChargeItemsAsync(Id(cancellation)));
        Assert.Contains(_api.Fake.Calls, c => c.Operation == SumUpOperation.Refund);
        Assert.Equal((0.00m, 2, 0.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    /// <summary>The account of the subcategory changes to a Verrechnungskonto while the terminal waits for the card: the money is taken.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("3.00")]
    public async Task AccountChangedToVerrechnungskontoDuringACardPayment_RecordsAndSignsTheSale(string cash)
    {
        var cashPart = decimal.Parse(cash, CultureInfo.InvariantCulture);
        var setup = await _api.SeedAsync();
        var (category, card) = await CommissionAsync(await ProceedsAccountAsync(10m));
        var clearing = await ClearingAccountAsync();
        await StartAsync(setup.RegisterId, StartBody(
            cashPart, null, SaleApi.Line(card, 1m, 5.00m), SaleApi.Line(setup.ArticleId, 1m, 12.00m), SaleApi.Line(card, 1m, 3.00m)));
        await PosTestData.ExecuteAsync(_factory, "UPDATE Categories SET ProceedsAccountId = @a WHERE Id = @c", ("@a", clearing), ("@c", category));

        var sale = await SettleAsync(setup.RegisterId);

        Assert.Equal(20.00m, sale.GetProperty("total").GetDecimal());
        var lines = await LinesAsync(Id(sale));
        foreach (var line in new[] { lines[0], lines[2] })
        {
            Assert.Null(line.TaxRate);
            Assert.Null(line.TaxRateId);
            Assert.Equal(clearing, line.AccountId);
        }

        await AssertSignedAsync(Id(sale));
        Assert.Equal([(5.00m, 0m, ClearingCase), (12.00m, 20m, NormalCase), (3.00m, 0m, ClearingCase)], await ChargeItemsAsync(Id(sale)));
        Assert.Equal((cashPart, 1, 20.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.DoesNotContain(_api.Logs, l => l.Level == LogLevel.Error && l.Text.Contains("without a tax rate", StringComparison.Ordinal));
        await AssertNoStockAsync(card);

        var cancellation = await CancelOkAsync(setup.RegisterId, Id(sale));

        await AssertSignedAsync(Id(cancellation));
    }

    // ---- changes of the subcategory (spec "Edge cases")

    [Fact]
    public async Task ASubcategoryThatChangesItsAccount_AppliesItToLaterSales_AndRecordedOnesAndTheirCancellationKeepTheOld()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var proceeds = await ProceedsAccountAsync(20m);
        var (category, card) = await CommissionAsync(proceeds);
        var clearing = await ClearingAccountAsync();
        var before = await SellAsync(setup.RegisterId, SaleApi.Line(card, 1m, 5.00m));

        await PosTestData.ExecuteAsync(_factory, "UPDATE Categories SET ProceedsAccountId = @a WHERE Id = @c", ("@a", clearing), ("@c", category));
        var after = await SellAsync(setup.RegisterId, SaleApi.Line(card, 1m, 5.00m));
        var cancellation = await CancelOkAsync(setup.RegisterId, Id(before));

        var later = Assert.Single(await LinesAsync(Id(after)));
        Assert.Equal(((decimal?)null, clearing), (later.TaxRate, later.AccountId));
        foreach (var transaction in new[] { before, cancellation })
        {
            var line = Assert.Single(await LinesAsync(Id(transaction)));
            Assert.Equal(((decimal?)20m, proceeds), (line.TaxRate, line.AccountId));
        }
    }

    [Fact]
    public async Task AnArticleOfADeactivatedSubcategory_IsStillFoundAndSold()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var name = SaleApi.UniqueName("Stillgelegt");
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, await ProceedsAccountAsync(20m));
        var article = await PosTestData.SeedCommissionArticleAsync(_factory, category, name);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Categories SET IsActive = 0 WHERE Id = @c", ("@c", category));

        using var client = _factory.CreateClientAs(Caller.User);
        using var lookup = await client.GetAsync($"/api/articles/lookup?input={Uri.EscapeDataString(name)}");
        using var found = JsonDocument.Parse(await lookup.Content.ReadAsStringAsync());
        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(article, 1m, 5.00m));

        Assert.Equal(article, found.RootElement.GetProperty("matches")[0].GetProperty("id").GetGuid());
        Assert.Equal(5.00m, sale.GetProperty("total").GetDecimal());
    }
}
