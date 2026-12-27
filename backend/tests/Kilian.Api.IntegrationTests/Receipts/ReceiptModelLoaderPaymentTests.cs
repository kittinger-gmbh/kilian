using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Receipts;

/// <summary>
/// The payment parts of the receipt model (feature 012, T074; spec FR-032, research R10 item 9) built from the stored data: the
/// <c>RegisterTransactions</c> cash and card columns, <c>CardPayments</c> for a sale (code, brand, last four digits) and, for a cancellation,
/// the original payment found through <c>CardRefunds.CardPaymentId</c>. The fake terminal reports VISA and 4242 (T075).
/// </summary>
public sealed class ReceiptModelLoaderPaymentTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public ReceiptModelLoaderPaymentTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private async Task<ReceiptModel> LoadAsync(Guid transactionId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var model = await ReceiptModelLoader.LoadAsync(
            scope.ServiceProvider.GetRequiredService<KilianDbContext>(),
            scope.ServiceProvider.GetRequiredService<ShopClock>(),
            transactionId,
            ReceiptCopyKind.None,
            outage: false,
            CancellationToken.None);
        return model ?? throw new InvalidOperationException("The transaction has no fiscal receipt.");
    }

    /// <summary>A sale paid by card (and <paramref name="cashPart"/> in cash with <paramref name="given"/> handed over), settled through the fake terminal.</summary>
    private async Task<(CardPaymentApi.Setup Setup, Guid SaleId)> SellAsync(decimal price, decimal cashPart = 0m, decimal? given = null)
    {
        var setup = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();
        using var started = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(saleId, setup.ArticleId, price, cashPart, given));
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (json, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        return (setup, saleId);
    }

    private async Task<Guid> CancelAsync(CardPaymentApi.Setup setup, Guid saleId)
    {
        var cancellation = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/transactions/{saleId}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = cancellation.ToString() }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return cancellation;
    }

    [Fact]
    public async Task ACardSale_CarriesTheCardPartWithTheCodeTheBrandAndTheLastFourDigits()
    {
        var (_, saleId) = await SellAsync(25.00m);

        var model = await LoadAsync(saleId);

        Assert.Equal(ReceiptKind.Sale, model.Kind);
        Assert.Equal(25.00m, model.Total);
        Assert.Equal(25.00m, model.CardAmount);
        Assert.Equal(0m, model.CashPart ?? 0m);
        Assert.Null(model.Given);
        Assert.StartsWith("FAKE", model.CardCode);
        Assert.Equal("VISA", model.CardBrand);
        Assert.Equal("4242", model.CardLast4);
        Assert.False(model.IsRefund);
    }

    [Fact]
    public async Task ASplitSale_CarriesTheCashPartTheGivenAmountTheChangeAndTheCardPart()
    {
        var (_, saleId) = await SellAsync(47.30m, cashPart: 20.00m, given: 50.00m);

        var model = await LoadAsync(saleId);

        Assert.Equal(47.30m, model.Total);
        Assert.Equal(20.00m, model.CashPart);
        Assert.Equal(50.00m, model.Given);
        Assert.Equal(30.00m, model.Change);
        Assert.Equal(27.30m, model.CardAmount);
        Assert.Equal("VISA", model.CardBrand);
    }

    [Fact]
    public async Task ACardSaleWhoseTerminalReportedNoCard_HasNoBrandAndNoDigits()
    {
        var (_, saleId) = await SellAsync(25.00m);
        await PosTestData.ExecuteAsync(_factory, "UPDATE CardPayments SET CardType = NULL, CardLast4 = NULL WHERE SaleId = @s", ("@s", saleId));

        var model = await LoadAsync(saleId);

        Assert.Equal(25.00m, model.CardAmount);
        Assert.StartsWith("FAKE", model.CardCode);
        Assert.Null(model.CardBrand);
        Assert.Null(model.CardLast4);
    }

    [Fact]
    public async Task ACancellationOfACardSale_IsARefundWithTheOriginalsCodeAndCard()
    {
        var (setup, saleId) = await SellAsync(25.00m);
        var cancellation = await CancelAsync(setup, saleId);
        var original = await LoadAsync(saleId);

        var model = await LoadAsync(cancellation);

        Assert.Equal(ReceiptKind.Cancellation, model.Kind);
        Assert.True(model.IsRefund);
        Assert.Equal(-25.00m, model.Total);
        Assert.Equal(-25.00m, model.CardAmount);
        Assert.Equal(0m, model.CashPart ?? 0m);
        Assert.Equal(original.CardCode, model.CardCode);
        Assert.Equal("VISA", model.CardBrand);
        Assert.Equal("4242", model.CardLast4);
    }

    [Fact]
    public async Task ACancellationOfASplitSale_PaysTheCashPartOutAndRefundsTheCardPart()
    {
        var (setup, saleId) = await SellAsync(47.30m, cashPart: 20.00m, given: 50.00m);
        var cancellation = await CancelAsync(setup, saleId);

        var model = await LoadAsync(cancellation);

        Assert.True(model.IsRefund);
        Assert.Equal(-47.30m, model.Total);
        Assert.Equal(-20.00m, model.CashPart);
        Assert.Equal(-27.30m, model.CardAmount);
        Assert.Null(model.Given);
    }

    [Fact]
    public async Task ACashSale_HasNoCardPartAndKeepsItsGivenAmount()
    {
        var setup = await _api.SeedAsync();
        using var client = _factory.CreateClientAs(Caller.User);
        var id = Guid.CreateVersion7();
        var sale = SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m));
        sale["given"] = 10.00m;
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var model = await LoadAsync(id);

        Assert.Null(model.CardAmount);
        Assert.Null(model.CardCode);
        Assert.Null(model.CardBrand);
        Assert.Null(model.CardLast4);
        Assert.False(model.IsRefund);
        Assert.Equal(10.00m, model.Given);
        Assert.Equal(0.10m, model.Change);
    }

    // ----- tax table (research R12 of feature 017): the stored amounts, not a second distribution of the discount -----

    /// <summary>
    /// 2,99 and 4,99 at 20 % and 5,90 at 10 % with 1,00 discount: the line by line distribution stores 7,40 and 5,48 gross, a
    /// second distribution per rate would give 7,41 and 5,47.
    /// </summary>
    private async Task<(CardPaymentApi.Setup Setup, Guid SaleId)> SellMixedRatesWithDiscountAsync()
    {
        var setup = await _api.SeedAsync();
        var second = await SaleApi.SeedArticleAsync(_factory, 20m);
        var reduced = await SaleApi.SeedArticleAsync(_factory, 10m);
        var id = Guid.CreateVersion7();
        var sale = SaleApi.Sale(
            id,
            SaleApi.Line(setup.ArticleId, 1, 2.99m),
            SaleApi.Line(second, 1, 4.99m),
            SaleApi.Line(reduced, 1, 5.90m));
        sale["discount"] = new JsonObject { ["kind"] = "amount", ["value"] = 1.00m };
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (setup, id);
    }

    /// <summary>The receipt's tax table has, per rate, exactly the gross, net and tax of <c>RegisterSaleTaxTotals</c>.</summary>
    private async Task AssertTaxTableIsTheStoredOneAsync(Guid transactionId)
    {
        var table = ReceiptRenderer.Describe(await LoadAsync(transactionId)).TaxTable;
        var stored = await PosTestData.TaxTotalsAsync(_factory, transactionId);

        Assert.Equal(
            stored.Select(t => (t.TaxRate, t.Gross, t.Net, t.Tax)).OrderBy(t => t.TaxRate),
            table.Select(r => (TaxRate: r.Rate!.Value, r.Gross, Net: r.Net!.Value, Tax: r.Tax!.Value)).OrderBy(t => t.TaxRate));
    }

    [Fact]
    public async Task ADiscountedSaleOfTwoRates_HasTheStoredAmountsInItsTaxTable()
    {
        var (_, saleId) = await SellMixedRatesWithDiscountAsync();

        await AssertTaxTableIsTheStoredOneAsync(saleId);
    }

    [Fact]
    public async Task ACancellationOfADiscountedSaleOfTwoRates_HasTheStoredAmountsInItsTaxTable()
    {
        var (setup, saleId) = await SellMixedRatesWithDiscountAsync();
        var cancellation = await CancelAsync(setup, saleId);

        await AssertTaxTableIsTheStoredOneAsync(cancellation);
    }

    /// <summary>9,99 at 20 % contains 1,665 tax: the sale stores 1,67 tax and 8,32 net (the tax is rounded, not the net).</summary>
    [Fact]
    public async Task ASaleWhoseTaxEndsOnHalfACent_HasTheStoredAmountsInItsTaxTable()
    {
        var setup = await _api.SeedAsync();
        var id = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.99m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        await AssertTaxTableIsTheStoredOneAsync(id);
    }
}
