using System.Net;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Maintenance;

/// <summary>
/// <c>GET /api/customers/retention-due</c> (feature 015, US5, FR-046b): Admin only; the customers due within 30 days (overdue ones too) with
/// <c>dueOn</c> and the action the sweep will take, by due date; anonymised customers are not listed. Written before the endpoint (T101).
/// </summary>
public sealed class RetentionDueListTests
{
    private const string Route = "/api/customers/retention-due";

    private static async Task<Guid> Seed(KilianFactory factory, string firstName = "Anna", string lastName = "Muster", Kilian.Api.Customers.CustomerStatus status = Kilian.Api.Customers.CustomerStatus.Active) =>
        (await SeedWithCard(factory, firstName, lastName, null, status)).Id;

    private static KilianFactory NewFactory()
    {
        var factory = new KilianFactory();
        _ = factory.CreateClient();
        return factory;
    }

    [Fact]
    public async Task ForAUser_IsForbidden_AndWithoutLogin_Unauthorized()
    {
        using var factory = NewFactory();

        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClientAs(Caller.User).GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Route)).StatusCode);
    }

    [Fact]
    public async Task ListsTheCustomersDueWithinThirtyDays_ByDueDate_WithTheAction_AndSkipsTheRest()
    {
        using var factory = NewFactory();
        // Seeded on 2026-03-14: due 2029-03-14 without a sale. Sales move the due date.
        var dueLater = await Seed(factory, "Spaet", "Spaet");                       // no sale: due 2029-03-14, delete
        var dueFirst = await Seed(factory, "Frueh", "Frueh");
        await CustomerTestData.SeedSaleForCustomerAsync(factory, dueFirst, recordedAt: new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero)); // 2029-03-01, anonymise
        var tooFar = await Seed(factory, "Fern", "Fern");
        await CustomerTestData.SeedSaleForCustomerAsync(factory, tooFar, recordedAt: new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));   // 2029-06-01
        var anonymised = await Seed(factory, "x", "y", Kilian.Api.Customers.CustomerStatus.Anonymised);
        await CustomerTestData.SeedSaleForCustomerAsync(factory, anonymised, recordedAt: new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero));
        factory.Time.SetUtcNow(new DateTimeOffset(2029, 2, 28, 12, 0, 0, TimeSpan.Zero)); // window ends 2029-03-30

        var response = await factory.CreateClientAs(Caller.Admin).GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = (await ReadJson(response)).EnumerateArray().ToList();
        Assert.Equal([dueFirst.ToString(), dueLater.ToString()], rows.Select(r => r.GetProperty("customer").GetProperty("id").GetString()!).ToArray());
        Assert.Equal(["2029-03-01", "2029-03-14"], rows.Select(r => r.GetProperty("dueOn").GetString()!).ToArray());
        Assert.Equal(["anonymise", "delete"], rows.Select(r => r.GetProperty("action").GetString()!).ToArray());
    }
}
