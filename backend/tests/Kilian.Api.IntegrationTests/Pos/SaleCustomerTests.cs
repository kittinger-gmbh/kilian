using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Finalizing a sale with a linked customer (feature 015, US2, FR-027 to FR-029, research R5 and R6, contract <c>SaleInput</c>): the sale
/// stores the customer snapshot (level name, percent, sum of the default line discounts), per line the percent, the source (entered or
/// customer default) and the eligibility; the server recomputes the euro amounts and ignores client totals; a later change of the customer
/// leaves the stored sale unchanged; <c>Customers.LastSaleAt</c> moves to the sale's <c>RecordedAt</c>. Validation codes of the line
/// discount fields are part of the same contract. Written before the till fields exist: red until T070 and T071.
/// </summary>
public sealed class SaleCustomerTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleCustomerTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static decimal Money(JsonElement element, string property) => element.GetProperty(property).GetDecimal();

    /// <summary>A customer with an active status and a card, seeded through the database.</summary>
    private static Task<Guid> SeedActiveCustomerAsync(KilianFactory factory) => CustomerTestData.SeedCustomerAsync(factory, "Anna", SaleApi.UniqueName("Muster"), CustomerApi.NextSeededCard());

    [Fact]
    public async Task Finalize_WithCustomer_RecordsSnapshotAndDefaultLineDiscount()
    {
        // Basket 100,00 €, customer with 10 %: the line carries the default, the sale records the link and the level snapshot (FR-027, FR-029).
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Gutschein"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m, "Stammkunde");
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 90.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        // The subtotal is the sum of the line totals after the line discounts (010), so it carries the customer default.
        Assert.Equal(90.00m, Money(json, "subtotal"));
        Assert.Equal(90.00m, Money(json, "total"));

        var snapshot = await CustomerSaleApi.SnapshotAsync(_factory, id);
        Assert.NotNull(snapshot);
        Assert.Equal(customer, snapshot.CustomerId);
        Assert.Equal("Stammkunde", snapshot.LevelName);
        Assert.Equal(10m, snapshot.Percent);
        Assert.Equal(10.00m, snapshot.Amount);

        var lines = await CustomerSaleApi.LinesAsync(_factory, id);
        var stored = Assert.Single(lines);
        Assert.Equal(10.00m, stored.LineDiscount);
        Assert.Equal(10m, stored.Percent);
        Assert.Equal(CustomerSaleApi.SourceCustomer, stored.Source);
        Assert.True(stored.Eligible);
        Assert.Equal(90.00m, stored.LineTotal);
    }

    [Fact]
    public async Task Finalize_RecomputesEuroAmounts_AndIgnoresClientTotals()
    {
        // The client sends a wrong line discount amount and a wrong total: the server computes 10 % of 100,00 € and 90,00 € (R5).
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Kerze"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m);
        sale["total"] = 1.00m;
        sale["subtotal"] = 1.00m;
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 100.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(90.00m, Money(json, "total"));
        Assert.Equal(10.00m, (await CustomerSaleApi.LinesAsync(_factory, id)).Single().LineDiscount);
        Assert.Equal(10.00m, (await CustomerSaleApi.SnapshotAsync(_factory, id))!.Amount);
    }

    [Fact]
    public async Task LaterChangeOfLevelOrCustomer_LeavesTheStoredSaleUnchanged()
    {
        // US2-9: the level of the customer changes after the sale; the stored snapshot and the line percents stay as they were.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Vase"));
        var level = await CustomerTestData.SeedDiscountLevelAsync(_factory, 10m, SaleApi.UniqueName("Silber"));
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, "Berta", SaleApi.UniqueName("Muster"), CustomerApi.NextSeededCard(), discountLevelId: level);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 50.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m, "Silber");
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 45.00m))).StatusCode);

        var newLevel = await CustomerTestData.SeedDiscountLevelAsync(_factory, 20m, SaleApi.UniqueName("Gold"));
        await PosTestData.ExecuteAsync(_factory, "UPDATE Customers SET DiscountLevelId = @l WHERE Id = @c", ("@l", newLevel), ("@c", customer));

        var snapshot = await CustomerSaleApi.SnapshotAsync(_factory, id);
        Assert.NotNull(snapshot);
        Assert.Equal("Silber", snapshot.LevelName);
        Assert.Equal(10m, snapshot.Percent);
        Assert.Equal(5.00m, snapshot.Amount);
        Assert.Equal(10m, (await CustomerSaleApi.LinesAsync(_factory, id)).Single().Percent);
    }

    [Fact]
    public async Task OnePercentOfTenCents_StoresPercentAndSource_WithZeroDiscount()
    {
        // FR-027b: 1 % of 0,10 € rounds to 0,00 €, but the percent and the source stay on the line.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Pfefferminz"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 0.10m), 1m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 1m);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 0.10m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var stored = Assert.Single(await CustomerSaleApi.LinesAsync(_factory, id));
        Assert.Equal(0.00m, stored.LineDiscount);
        Assert.Equal(1m, stored.Percent);
        Assert.Equal(CustomerSaleApi.SourceCustomer, stored.Source);
        Assert.Equal(0.10m, stored.LineTotal);
        Assert.Equal(0.00m, (await CustomerSaleApi.SnapshotAsync(_factory, id))!.Amount);
    }

    [Fact]
    public async Task EnteredPercent_ReplacesTheDefault_AndSnapshotSumsOnlyTheDefaults()
    {
        // US2-6: the cashier enters 15 % on a line with the 10 % default: the line is entered, the snapshot sums no default.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Teller"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 15m, "entered", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 85.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var stored = Assert.Single(await CustomerSaleApi.LinesAsync(_factory, id));
        Assert.Equal(15.00m, stored.LineDiscount);
        Assert.Equal(15m, stored.Percent);
        Assert.Equal(CustomerSaleApi.SourceEntered, stored.Source);
        Assert.Equal(0.00m, (await CustomerSaleApi.SnapshotAsync(_factory, id))!.Amount);
    }

    [Fact]
    public async Task ExplicitRemoval_IsStoredAsEnteredWithZeroDiscount_AndNoDefaultIsApplied()
    {
        // US2-6 and FR-027a: entering 0 removes the default; the line stays without discount for the rest of the sale.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Schal"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m, lineDiscount: 0m), null, "entered", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 100.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(100.00m, Money(await ArticleApi.ReadJson(response), "total"));
        var stored = Assert.Single(await CustomerSaleApi.LinesAsync(_factory, id));
        Assert.Equal(0.00m, stored.LineDiscount);
        Assert.Null(stored.Percent);
        Assert.Equal(CustomerSaleApi.SourceEntered, stored.Source);
        Assert.Equal(0.00m, (await CustomerSaleApi.SnapshotAsync(_factory, id))!.Amount);
    }

    [Fact]
    public async Task CustomerWithoutLevel_StoresANullLevelName()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Heft"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 40.00m), null, null, true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 0m, levelName: null);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 40.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var snapshot = await CustomerSaleApi.SnapshotAsync(_factory, id);
        Assert.Equal(customer, snapshot!.CustomerId);
        Assert.Null(snapshot.LevelName);
        Assert.Equal(0m, snapshot.Percent);
        Assert.Equal(0.00m, snapshot.Amount);
    }

    [Fact]
    public async Task ZeroPercentLevel_LinksWithoutDiscountLines()
    {
        // A 0 % level links the customer; no line gets a customer discount (the snapshot keeps the 0 %).
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Brief"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 40.00m), null, null, true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 0m, "Neukunde");
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 40.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var snapshot = await CustomerSaleApi.SnapshotAsync(_factory, id);
        Assert.Equal(customer, snapshot!.CustomerId);
        Assert.Equal(0m, snapshot.Percent);
        Assert.Equal(0.00m, snapshot.Amount);
        var stored = Assert.Single(await CustomerSaleApi.LinesAsync(_factory, id));
        Assert.NotEqual(CustomerSaleApi.SourceCustomer, stored.Source);
        Assert.Equal(0.00m, stored.LineDiscount);
        Assert.Equal(40.00m, stored.LineTotal);
    }

    [Fact]
    public async Task ReturnLineWithDefault_IsRefundedAtTheDiscountedPrice()
    {
        // Sign-aware (FR-027): a return of 20,00 € with the 10 % default refunds 18,00 €; the sale total is 90,00 - 18,00 = 72,00 €.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Hose"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var sold = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var returnedArticle = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Jacke"));
        var returned = CustomerSaleApi.WithCustomerFields(SaleApi.Line(returnedArticle, -1m, 20.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, sold, returned), customer, 10m);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 72.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(72.00m, Money(await ArticleApi.ReadJson(response), "total"));
        var lines = await CustomerSaleApi.LinesAsync(_factory, id);
        Assert.Equal((90.00m, -18.00m), (lines[0].LineTotal, lines[1].LineTotal));
        Assert.Equal(2.00m, lines[1].LineDiscount);
        Assert.Equal(12.00m, (await CustomerSaleApi.SnapshotAsync(_factory, id))!.Amount);
    }

    [Fact]
    public async Task LastSaleAt_MovesToTheRecordedAtOfTheSale()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Tasse"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var id = Guid.CreateVersion7();
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, SaleApi.Line(article, 1m, 5.00m)), customer, 0m);
        using var client = _api.As(Caller.User);

        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 5.00m))).StatusCode);

        var recordedAt = (await CustomerSaleApi.SnapshotAsync(_factory, id))!.RecordedAt;
        Assert.Equal(recordedAt, await CustomerSaleApi.LastSaleAtAsync(_factory, customer));
    }

    [Theory]
    [InlineData("ambiguous")]
    [InlineData("outOfRange")]
    [InlineData("tooManyDecimals")]
    [InlineData("noCustomer")]
    public async Task InvalidLineDiscounts_AreRefusedWithTheirCode(string scenario)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Glas"));
        var customer = await SeedActiveCustomerAsync(_factory);
        var (line, sale, expected) = scenario switch
        {
            // An amount and a percent on one line (the two are mutually exclusive).
            "ambiguous" => (CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m, lineDiscount: 5m), 10m, "entered"), true, "lineDiscount.ambiguous"),
            "outOfRange" => (CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 101m, "entered"), true, "lineDiscountPercent.outOfRange"),
            "tooManyDecimals" => (CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10.555m, "entered"), true, "lineDiscountPercent.tooManyDecimals"),
            _ => (CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer"), false, "lineDiscount.noCustomer"),
        };
        var id = Guid.CreateVersion7();
        var body = SaleApi.Sale(id, line);
        if (sale)
        {
            CustomerSaleApi.WithCustomer(body, customer, 10m);
        }

        using var client = _api.As(Caller.User);
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(body, 100.00m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expected, CustomerSaleApi.AllErrorCodes(await ArticleApi.ReadJson(response)));
        Assert.Null(await CustomerSaleApi.SnapshotAsync(_factory, id));
    }

    [Fact]
    public async Task OldClient_WithoutTheNewFields_DefaultsToEnteredAndEligible()
    {
        // A 010 client: no customer, no line fields. A line discount of 1,00 € is stored as entered and eligible (contract default).
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Schüssel"));
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(SaleApi.Sale(id, SaleApi.Line(article, 1m, 10.00m, lineDiscount: 1.00m)), 9.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null((await CustomerSaleApi.SnapshotAsync(_factory, id))!.CustomerId);
        var stored = Assert.Single(await CustomerSaleApi.LinesAsync(_factory, id));
        Assert.Equal(CustomerSaleApi.SourceEntered, stored.Source);
        Assert.Null(stored.Percent);
        Assert.True(stored.Eligible);
    }
}
