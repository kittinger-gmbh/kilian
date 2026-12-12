using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The customer of a sale that is paid by card (feature 015, US2; 013 amendment R5): the stored sale input (<c>CardPayments.SaleRequest</c>)
/// carries <c>customer</c> and the new line fields, the till reads them back after a reload (<c>basketFromSale</c>), an input stored before
/// the feature reads as entered and eligible, and a start with an inactive customer is refused with <c>customerInactive</c>. Written before
/// the card payment carries the fields: red until T073.
/// </summary>
public sealed class CardPaymentCustomerTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentCustomerTests()
    {
        _api = new CardPaymentApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private KilianFactory Factory => _api.Factory;

    /// <summary>The start body of one article at 100,00 € with the customer linked at 10 % and the default on the line.</summary>
    private static JsonObject CustomerStartBody(Guid saleId, Guid article, Guid customer)
    {
        var body = CardPaymentApi.StartBody(saleId, article, 100.00m, cashPart: 0m);
        var sale = (JsonObject)body["sale"]!;
        CustomerSaleApi.WithCustomer(sale, customer, 10m, "Stammkunde");
        CustomerSaleApi.WithCustomerFields((JsonObject)sale["lines"]![0]!, 10m, "customer", true);
        return body;
    }

    [Fact]
    public async Task Start_StoresTheCustomerAndLineFields_AndRestoresThemAfterReload()
    {
        var setup = await _api.SeedAsync();
        var customer = await CustomerTestData.SeedCustomerAsync(Factory, "Gerda", SaleApi.UniqueName("Karte"), CustomerApi.NextSeededCard());
        var saleId = Guid.CreateVersion7();

        var response = await _api.StartAsync(setup.RegisterId, CustomerStartBody(saleId, setup.ArticleId, customer));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var started = await CardPaymentApi.ReadAsync(response);
        var sale = started.GetProperty("sale");
        Assert.Equal(customer.ToString(), sale.GetProperty("customer").GetProperty("id").GetString());
        Assert.Equal(10m, sale.GetProperty("customer").GetProperty("discountPercent").GetDecimal());
        var line = sale.GetProperty("lines")[0];
        Assert.Equal("customer", line.GetProperty("lineDiscountSource").GetString());
        Assert.Equal(10m, line.GetProperty("lineDiscountPercent").GetDecimal());
        Assert.True(line.GetProperty("customerDiscountEligible").GetBoolean());

        // After a reload the till gets the same basket back from the poll (basketFromSale).
        var (polled, _) = await _api.PollAsync(setup.RegisterId);
        var restored = polled.GetProperty("sale");
        Assert.Equal(customer.ToString(), restored.GetProperty("customer").GetProperty("id").GetString());
        Assert.Equal("customer", restored.GetProperty("lines")[0].GetProperty("lineDiscountSource").GetString());
        Assert.Equal(10m, restored.GetProperty("lines")[0].GetProperty("lineDiscountPercent").GetDecimal());
    }

    [Fact]
    public async Task StoredInputWithoutTheNewFields_ReadsAsEnteredAndEligible()
    {
        // An input stored before the feature (no customer, no line fields) is read back with the contract defaults.
        var setup = await _api.SeedAsync();
        var paymentId = (await _api.StartOkAsync(setup, 20.00m)).GetProperty("id").GetGuid();
        var legacy = $$"""
            {"sale":{"id":"{{Guid.CreateVersion7()}}","lines":[{"articleId":"{{setup.ArticleId}}","count":1,"unitPrice":20.00,"lineDiscount":1.00}],"paymentMethod":"card"},"cashPart":0,"given":null}
            """;
        await PosTestData.ExecuteAsync(Factory, "UPDATE CardPayments SET SaleRequest = @j WHERE Id = @id", ("@id", paymentId), ("@j", legacy));

        var (polled, _) = await _api.PollAsync(setup.RegisterId);

        var line = polled.GetProperty("sale").GetProperty("lines")[0];
        Assert.Equal("entered", line.GetProperty("lineDiscountSource").GetString());
        Assert.True(line.GetProperty("customerDiscountEligible").GetBoolean());
        Assert.Equal(JsonValueKind.Null, polled.GetProperty("sale").GetProperty("customer").ValueKind);
    }

    [Fact]
    public async Task Start_WithAnInactiveCustomer_IsRefusedWithCustomerInactive()
    {
        var setup = await _api.SeedAsync();
        var customer = await CustomerTestData.SeedCustomerAsync(
            Factory,
            "Hilde",
            SaleApi.UniqueName("Pausiert"),
            CustomerApi.NextSeededCard(),
            status: Kilian.Api.Customers.CustomerStatus.Deactivated);

        var response = await _api.StartAsync(setup.RegisterId, CustomerStartBody(Guid.CreateVersion7(), setup.ArticleId, customer));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerInactive", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }
}
