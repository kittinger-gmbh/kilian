using System.Net;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// The sales of a customer and the revenue on the details (feature 015, US4; FR-033–FR-035, FR-046a). Written before the endpoint
/// (T085): <c>GET /api/customers/{id}/sales</c>, <c>revenue</c>, <c>salesCount</c>, <c>hasSales</c>, <c>lastSaleAt</c> and
/// <c>retentionDueOn</c> (Admins only). Sales are seeded through the database (<see cref="CustomerTestData"/>): the till does not set
/// the customer link yet.
/// </summary>
public sealed class CustomerSalesTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public CustomerSalesTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient User() => _factory.CreateClientAs(Caller.User);

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string SalesUrl(Guid id) => $"/api/customers/{id}/sales";

    private static string DetailsUrl(Guid id) => $"/api/customers/{id}";

    private static DateTimeOffset At(int day, int hour) => new(2026, 3, day, hour, 0, 0, TimeSpan.Zero);

    /// <summary>An active customer with a card (the database requires one while the customer is not anonymised).</summary>
    private Task<Guid> Customer(string firstName, string lastName, DateTimeOffset? lastSaleAt = null) =>
        CustomerTestData.SeedCustomerAsync(_factory, firstName, lastName, NextSeededCard(), lastSaleAt: lastSaleAt);

    [Fact]
    public async Task Sales_ListNewestFirst_WithKindCancelledFlagRegisterAndAmounts()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 10m, At(1, 9), discountAmount: 1.50m);
        var second = await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 25m, At(1, 10));
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 5m, At(1, 11));
        await CustomerTestData.SeedCancellationForCustomerAsync(_factory, second, At(1, 12));

        var response = await User().GetAsync(SalesUrl(customerId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadJson(response);
        Assert.Equal(4, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(50, page.GetProperty("pageSize").GetInt32());

        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(4, items.Count);
        Assert.Equal(new[] { "cancellation", "sale", "sale", "sale" }, items.Select(i => i.GetProperty("kind").GetString()).ToArray());
        Assert.Equal(At(1, 12), items[0].GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(At(1, 11), items[1].GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(At(1, 10), items[2].GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(At(1, 9), items[3].GetProperty("recordedAt").GetDateTimeOffset());

        // The cancellation carries the negated total; the cancelled sale is flagged.
        Assert.Equal(-25m, items[0].GetProperty("total").GetDecimal());
        Assert.False(items[0].GetProperty("cancelled").GetBoolean());
        Assert.True(items[2].GetProperty("cancelled").GetBoolean());
        Assert.False(items[1].GetProperty("cancelled").GetBoolean());
        Assert.Equal(10m, items[3].GetProperty("total").GetDecimal());
        Assert.Equal(1.50m, items[3].GetProperty("customerDiscount").GetDecimal());

        var register = items[3].GetProperty("register");
        Assert.NotEqual(Guid.Empty, register.GetProperty("id").GetGuid());
        Assert.False(string.IsNullOrWhiteSpace(register.GetProperty("name").GetString()));
        Assert.True(items[3].GetProperty("number").GetInt32() > 0);
    }

    [Fact]
    public async Task Sales_PagesOf50_WithTotal()
    {
        var customerId = await Customer("Paula", "Pagina");
        for (var i = 0; i < 51; i++)
        {
            await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 1m, At(2, 8).AddMinutes(i));
        }

        var firstPage = await ReadJson(await User().GetAsync(SalesUrl(customerId)));
        var secondPage = await ReadJson(await User().GetAsync($"{SalesUrl(customerId)}?page=2"));

        Assert.Equal(51, firstPage.GetProperty("total").GetInt32());
        Assert.Equal(50, firstPage.GetProperty("items").GetArrayLength());
        Assert.Equal(1, secondPage.GetProperty("items").GetArrayLength());
        Assert.Equal(2, secondPage.GetProperty("page").GetInt32());
        Assert.Equal(51, secondPage.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Sales_OfCustomerWithoutSales_IsAnEmptyPage()
    {
        var customerId = await Customer("Leo", "Leer");

        var page = await ReadJson(await User().GetAsync(SalesUrl(customerId)));

        Assert.Equal(0, page.GetProperty("total").GetInt32());
        Assert.Empty(page.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Details_RevenueIsSalesMinusCancellations_SalesCountExcludesCancelled()
    {
        var customerId = await Customer("Clara", "Umsatz");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 10m, At(3, 9));
        var cancelled = await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 25m, At(3, 10));
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, customerId, 5m, At(3, 11));
        await CustomerTestData.SeedCancellationForCustomerAsync(_factory, cancelled, At(3, 12));

        var response = await User().GetAsync(DetailsUrl(customerId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await ReadJson(response);
        // Sales 10 + 25 + 5 = 40, minus the cancellation of 25.
        Assert.Equal(15m, details.GetProperty("revenue").GetDecimal());
        Assert.Equal(2, details.GetProperty("salesCount").GetInt32());
        Assert.True(details.GetProperty("hasSales").GetBoolean());
        Assert.Equal(At(3, 11), details.GetProperty("lastSaleAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Details_CustomerWithoutSales_HasZeroRevenueAndNoLastSale()
    {
        var customerId = await Customer("Felix", "Ohne");

        var details = await ReadJson(await User().GetAsync(DetailsUrl(customerId)));

        Assert.Equal(0m, details.GetProperty("revenue").GetDecimal());
        Assert.Equal(0, details.GetProperty("salesCount").GetInt32());
        Assert.False(details.GetProperty("hasSales").GetBoolean());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("lastSaleAt").ValueKind);
    }

    [Fact]
    public async Task RetentionDueOn_IsShownOnlyToCustomersManage_AndUsesTheViennaDateOfTheLastSalePlusThreeYears()
    {
        // 23:30 UTC on 4 March 2026 is already 5 March in Vienna (CET): the due date is 5 March 2029.
        var customerId = await Customer("Rita", "Frist", new DateTimeOffset(2026, 3, 4, 23, 30, 0, TimeSpan.Zero));

        var asAdmin = await ReadJson(await Admin().GetAsync(DetailsUrl(customerId)));
        var asUser = await ReadJson(await User().GetAsync(DetailsUrl(customerId)));

        Assert.Equal("2029-03-05", asAdmin.GetProperty("retentionDueOn").GetString());
        Assert.False(asUser.TryGetProperty("retentionDueOn", out var userValue) && userValue.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task RetentionDueOn_WithoutSales_FallsBackToTheCreationDate()
    {
        // The fake clock is at FixedNow (14 March 2026, 09:26 UTC): created on 14 March in Vienna.
        var customerId = await Customer("Tom", "Anlage");

        var details = await ReadJson(await Admin().GetAsync(DetailsUrl(customerId)));

        Assert.Equal("2029-03-14", details.GetProperty("retentionDueOn").GetString());
    }

    [Fact]
    public async Task UnknownCustomer_IsNotFound_ForDetailsAndSales()
    {
        var unknown = Guid.CreateVersion7();

        Assert.Equal(HttpStatusCode.NotFound, (await User().GetAsync(DetailsUrl(unknown))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await User().GetAsync(SalesUrl(unknown))).StatusCode);
    }
}
