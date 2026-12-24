using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.TaxRates;

/// <summary>
/// The RKSV category of a tax rate (feature 012, T053; data-model.md "Changed: TaxRates", research R16). Required on create once any
/// register is in operation (<c>RegisterFiscalStates.Status</c> 2 or more), optional before. Every test has its own database, because
/// the rule looks at every register of the database.
/// </summary>
public sealed class TaxRateRksvCategoryTests
{
    private const string Url = "/api/tax-rates";
    private const byte TaxRateType = 1; // HistoryEntityType.TaxRate

    private static int _next = 4000;

    /// <summary>A percentage no other rate of this database uses.</summary>
    private static decimal Unique() => 1m + (Interlocked.Increment(ref _next) % 8000 / 100m);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>A register whose fiscal state is "connected" (1): not yet in operation, so the category stays optional.</summary>
    private static async Task SeedConnectedRegisterAsync(KilianFactory factory)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(factory, "Kasse RKSV");
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE RegisterFiscalStates SET Status = 1 WHERE RegisterId = @r",
            ("@r", registerId));
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, decimal percentage, string? rksvCategory = null) =>
        await client.PostAsync(Url, Json(rksvCategory is null
            ? $"{{\"percentage\":{percentage.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}"
            : $"{{\"percentage\":{percentage.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"rksvCategory\":{JsonSerializer.Serialize(rksvCategory)}}}"));

    private static async Task<int> RateCount(KilianFactory factory)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TaxRates";
        return (int)(await command.ExecuteScalarAsync())!;
    }

    // ---- optional before operation ----

    [Fact]
    public async Task Create_NoRegisterInOperation_CategoryIsOptional_AndReturnsNull()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);

        var response = await Post(client, Unique());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("rksvCategory").ValueKind);
    }

    [Fact]
    public async Task Create_RegisterConnectedButNotInOperation_CategoryIsStillOptional()
    {
        using var factory = new KilianFactory();
        await SeedConnectedRegisterAsync(factory);
        using var client = factory.CreateClientAs(Caller.Admin);

        var response = await Post(client, Unique());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // ---- required once a register is in operation ----

    [Fact]
    public async Task Create_RegisterInOperation_WithoutCategory_Returns400Required_AndSavesNothing()
    {
        using var factory = new KilianFactory();
        await FiscalTestData.SeedFiscalizedRegisterAsync(factory, "Kasse in Betrieb");
        using var client = factory.CreateClientAs(Caller.Admin);
        var before = await RateCount(factory);

        var response = await Post(client, Unique());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "rksvCategory"));
        Assert.Equal(before, await RateCount(factory));
    }

    [Fact]
    public async Task Create_RegisterInOperation_NonStringCategory_CountsAsAbsent_Returns400Required()
    {
        using var factory = new KilianFactory();
        await FiscalTestData.SeedFiscalizedRegisterAsync(factory, "Kasse Zahl");
        using var client = factory.CreateClientAs(Caller.Admin);

        var response = await client.PostAsync(Url, Json($"{{\"percentage\":{Unique().ToString(System.Globalization.CultureInfo.InvariantCulture)},\"rksvCategory\":1}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "rksvCategory"));
    }

    [Fact]
    public async Task Create_RegisterInOperation_WithNullCategory_Returns400Required()
    {
        using var factory = new KilianFactory();
        await FiscalTestData.SeedFiscalizedRegisterAsync(factory, "Kasse null");
        using var client = factory.CreateClientAs(Caller.Admin);

        var response = await client.PostAsync(Url, Json($"{{\"percentage\":{Unique().ToString(System.Globalization.CultureInfo.InvariantCulture)},\"rksvCategory\":null}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "rksvCategory"));
    }

    [Fact]
    public async Task Create_RegisterInOperation_WithCategory_Returns201()
    {
        using var factory = new KilianFactory();
        await FiscalTestData.SeedFiscalizedRegisterAsync(factory, "Kasse mit Kategorie");
        using var client = factory.CreateClientAs(Caller.Admin);

        var response = await Post(client, Unique(), "reduced2");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("reduced2", (await ReadJson(response)).GetProperty("rksvCategory").GetString());
    }

    // ---- values ----

    [Theory]
    [InlineData("normal")]
    [InlineData("reduced1")]
    [InlineData("reduced2")]
    [InlineData("zero")]
    [InlineData("special")]
    public async Task Create_EachCategoryValue_RoundTripsThroughListAndDetails(string category)
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var percentage = Unique();

        var created = await Post(client, percentage, category);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();

        var list = await ReadJson(await client.GetAsync(Url));
        var item = list.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(category, item.GetProperty("rksvCategory").GetString());

        var details = await ReadJson(await client.GetAsync($"{Url}/{id}"));
        Assert.Equal(category, details.GetProperty("rksvCategory").GetString());
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Normal")]
    [InlineData("NORMAL")]
    [InlineData("")]
    public async Task Create_UnknownCategoryValue_Returns400InvalidValue(string category)
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);

        var response = await Post(client, Unique(), category);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], Errors(await ReadJson(response), "rksvCategory"));
    }

    // ---- history ----

    [Fact]
    public async Task Create_RecordsTheCategoryInTheCreatedEntry_LikeTheOtherFields()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var created = await Post(client, Unique(), "zero");
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();

        var history = await ReadJson(await client.GetAsync($"{Url}/{id}/history"));

        var entry = Assert.Single(history.EnumerateArray());
        var changes = entry.GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["percentage", "isActive", "rksvCategory"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal(JsonValueKind.Null, changes[2].GetProperty("old").ValueKind);
        Assert.Equal("zero", changes[2].GetProperty("new").GetString());
    }

    [Fact]
    public async Task Create_WithoutCategory_RecordsANullCategoryInTheCreatedEntry()
    {
        using var factory = new KilianFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var created = await Post(client, Unique());
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();

        var history = await ReadJson(await client.GetAsync($"{Url}/{id}/history"));

        var changes = Assert.Single(history.EnumerateArray()).GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal("rksvCategory", changes[2].GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.Null, changes[2].GetProperty("new").ValueKind);
    }
}
