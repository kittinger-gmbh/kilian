using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.DiscountLevels;

/// <summary>
/// <c>DELETE /api/discount-levels/{id}</c> (feature 015, US3; FR-020): a level assigned to a customer is refused with
/// <c>discountLevelInUse</c> and the number of customers; a level that only past sale snapshots mention is deleted (US3-3).
/// </summary>
public sealed class DiscountLevelDeleteTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/discount-levels";
    private const byte DiscountLevelType = 13; // HistoryEntityType.DiscountLevel

    private static int _card = 800000;

    private readonly KilianFactory _factory;

    public DiscountLevelDeleteTests(KilianFactory factory) => _factory = factory;

    private static string NextCard() => "2147391" + Interlocked.Increment(ref _card).ToString("D6");

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"{Url}/{id}");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private async Task<T> Scalar<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    private Task<int> Rows(Guid id) => Scalar<int>("SELECT COUNT(*) FROM DiscountLevels WHERE Id = @id", ("@id", id));

    private Task<int> HistoryCount(Guid id) =>
        Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {DiscountLevelType} AND EntityId = @id", ("@id", id));

    private async Task<(Guid Id, string ETag)> Level(bool isDefault = false)
    {
        var id = await CustomerTestData.SeedDiscountLevelAsync(_factory, isDefault: isDefault);
        using var client = Admin();
        var response = await client.GetAsync($"{Url}/{id}");
        return (id, response.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Delete_UnusedLevel_Returns204_RemovesIt_AndKeepsAHistoryEntry()
    {
        using var client = Admin();
        var (id, etag) = await Level();

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await Rows(id));
        Assert.Equal(1, await HistoryCount(id));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_LevelUsedByCustomers_Is409_DiscountLevelInUse_WithCustomerCount_AndNothingChanges()
    {
        using var client = Admin();
        var (id, etag) = await Level();
        await CustomerTestData.SeedCustomerAsync(_factory, cardEan: NextCard(), discountLevelId: id);
        await CustomerTestData.SeedCustomerAsync(_factory, cardEan: NextCard(), discountLevelId: id);

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("discountLevelInUse", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("customerCount").GetInt32());
        Assert.Equal(1, await Rows(id));
        Assert.Equal(0, await HistoryCount(id));
    }

    [Fact]
    public async Task Delete_LevelUsedByDeactivatedCustomer_IsAlsoRefused()
    {
        using var client = Admin();
        var (id, etag) = await Level();
        await CustomerTestData.SeedCustomerAsync(_factory, cardEan: NextCard(), discountLevelId: id, status: Kilian.Api.Customers.CustomerStatus.Deactivated);

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, await Rows(id));
    }

    [Fact]
    public async Task Delete_LevelMentionedOnlyByPastSaleSnapshots_IsDeleted()
    {
        using var client = Admin();
        var (id, etag) = await Level();
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, cardEan: NextCard());
        var sale = await CustomerTestData.SeedSaleForCustomerAsync(_factory, customer, levelName: "Altes Niveau", discountPercent: 5m, discountAmount: 0.50m);

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await Rows(id));
        Assert.Equal(
            "Altes Niveau",
            await Scalar<string>("SELECT CustomerDiscountLevelName FROM RegisterTransactions WHERE Id = @id", ("@id", sale)));
    }

    [Fact]
    public async Task Delete_TheDefaultLevel_IsAllowed_AndLeavesNoDefault()
    {
        using var client = Admin();
        await Scalar<int>("UPDATE DiscountLevels SET IsDefault = 0 WHERE IsDefault = 1; SELECT 0");
        var (id, etag) = await Level(isDefault: true);

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM DiscountLevels WHERE IsDefault = 1"));
    }

    [Fact]
    public async Task Delete_WithoutIfMatch_Is428_StaleIsMatch_Is412_Unknown_Is404_AndNothingChanges()
    {
        using var client = Admin();
        var (id, _) = await Level();

        var missing = await Delete(client, id, null);
        var stale = await Delete(client, id, "\"0000000000000000\"");
        var unknown = await Delete(client, Guid.NewGuid(), "\"0000000000000000\"");

        Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(1, await Rows(id));
    }

    [Fact]
    public async Task Delete_ByUser_Is403()
    {
        var (id, etag) = await Level();
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await Delete(user, id, etag);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await Rows(id));
    }
}
