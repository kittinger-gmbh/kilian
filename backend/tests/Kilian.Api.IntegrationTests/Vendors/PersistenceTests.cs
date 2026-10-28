using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>SC-004: vendor data survives a restart, simulated by a new host instance against the same database.</summary>
public sealed class PersistenceTests
{
    [Fact]
    public async Task Vendor_SurvivesANewHostOnTheSameDatabase()
    {
        using var first = new KilianFactory();
        string vendorId;
        using (var admin = first.CreateClientAs(Caller.Admin))
        {
            var created = await admin.PostAsJsonAsync("/api/vendors", new { name = "Dekowelt GmbH", calculationFactor = 2.5 });

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            vendorId = body.RootElement.GetProperty("id").GetString()!;
        }

        using var second = new KilianFactory(first);
        using var reader = second.CreateClientAs(Caller.Admin);

        var response = await reader.GetAsync("/api/vendors");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var vendor = json.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == vendorId);
        Assert.Equal("Dekowelt GmbH", vendor.GetProperty("name").GetString());
        Assert.Equal(2.5m, vendor.GetProperty("calculationFactor").GetDecimal());
        Assert.True(vendor.GetProperty("isActive").GetBoolean());
    }
}
