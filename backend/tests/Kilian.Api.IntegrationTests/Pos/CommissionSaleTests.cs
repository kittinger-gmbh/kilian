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
/// <para>
/// Until the receipt and signature of lines on a Verrechnungskonto exist (phase 10, US5), such a sale is refused before anything is stored or
/// charged; only a card payment that was settled already (the account changed meanwhile) records it, unsigned. The tests of that interim
/// behaviour say so in their names.
/// </para>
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

    // ---- Verrechnungskonto: interim behaviour until phase 10

    [Fact]
    public async Task Interim_ACashSaleOnAVerrechnungskonto_FailsBeforeAnythingIsStored()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var (_, card) = await CommissionAsync(await ClearingAccountAsync());
        using var client = _factory.CreateClientAs(Caller.User);
        var id = Guid.CreateVersion7();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => SaleApi.RecordAsync(
            client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(candle, 1m, 9.90m), SaleApi.Line(card, 1m, 5.00m))));

        Assert.Contains("without a tax rate cannot be signed", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(0, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(0, await CountAsync("FiscalRequests", id));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("3.00")]
    public async Task Interim_ACardPaymentForAVerrechnungskonto_IsNeverStartedNorCharged(string cash)
    {
        var setup = await _api.SeedAsync();
        var (_, card) = await CommissionAsync(await ClearingAccountAsync());

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => _api.StartAsync(
            setup.RegisterId, StartBody(decimal.Parse(cash, CultureInfo.InvariantCulture), null, SaleApi.Line(card, 1m, 5.00m))));

        Assert.Contains("without a tax rate cannot be signed", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.CreateCheckout));
    }

    /// <summary>The account of the subcategory changes to a Verrechnungskonto while the terminal waits for the card: the money is taken.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("3.00")]
    public async Task Interim_AccountChangedToVerrechnungskontoDuringACardPayment_RecordsTheSaleUnsigned(string cash)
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
        Assert.Equal([5.00m, 12.00m, 3.00m], lines.Select(l => l.LineTotal));
        foreach (var line in new[] { lines[0], lines[2] })
        {
            Assert.Null(line.TaxRate);
            Assert.Null(line.TaxRateId);
            Assert.Equal(clearing, line.AccountId);
        }

        var tax = Assert.Single(await PosTestData.TaxTotalsAsync(_factory, Id(sale)));
        Assert.Equal((20m, 12.00m), (tax.TaxRate, tax.Gross));
        Assert.Equal(cashPart, sale.GetProperty("amount").GetDecimal());
        Assert.Equal((cashPart, 1, 20.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal([new MovementLine(card, 0, 2m), new MovementLine(setup.ArticleId, 1, 1m)], await MovementLinesAsync(Id(sale)));
        await AssertNoStockAsync(card);

        // Nothing is signed or printed with a wrong tax: there is no signature request and no automatic print at all.
        Assert.Equal(0, await CountAsync("FiscalRequests", Id(sale)));
        Assert.Equal(0, await CountAsync("FiscalReceipts", Id(sale)));
        Assert.Equal(0, await CountAsync("ReceiptPrints", Id(sale)));
        Assert.Contains(_api.Logs, l => l.Level == LogLevel.Error && l.Text.Contains("without a tax rate", StringComparison.Ordinal));

        // Its cancellation could not be signed either: refused before SumUp is asked to pay anything back.
        await Assert.ThrowsAsync<InvalidOperationException>(() => CancelAsync(setup.RegisterId, Id(sale)));
        Assert.DoesNotContain(_api.Fake.Calls, c => c.Operation == SumUpOperation.Refund);
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM CardRefunds WHERE OriginalTransactionId = @t", ("@t", Id(sale))));
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
    }
}
