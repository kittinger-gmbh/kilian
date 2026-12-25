using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The stamp on a yearly receipt (feature 012, T098 backend; spec FR-037): <c>PUT …/fiscal/yearly-receipts/{transactionId}/checked</c> (<c>fiscal.manage</c>) stamps it once (idempotent, the first stamp stays), the
/// warning <c>yearlyReceiptUnchecked</c> stays until every yearly receipt is stamped, a transaction that is no yearly receipt of the register is 404.
/// </summary>
public sealed class YearlyReceiptCheckedTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public YearlyReceiptCheckedTests(KilianFactory factory) => _factory = factory;

    private async Task<(Guid RegisterId, Guid Yearly, Guid Monthly)> SeedAsync()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        var yearly = await FiscalTestData.InsertTransactionAsync(_factory, register.RegisterId, 1, 8, dayId: null, amount: 0m);
        await FiscalTestData.SeedFiscalReceiptAsync(_factory, yearly, register.RegisterId, register.QueueId, register.ProfileVersionId, 1, status: 1, receiptIdentification: "ft1#1");
        var monthly = await FiscalTestData.InsertTransactionAsync(_factory, register.RegisterId, 2, 7, dayId: null, amount: 0m);
        await FiscalTestData.SeedFiscalReceiptAsync(_factory, monthly, register.RegisterId, register.QueueId, register.ProfileVersionId, 2, status: 1, receiptIdentification: "ft2#2");
        return (register.RegisterId, yearly, monthly);
    }

    private static string Url(Guid registerId, Guid transactionId) => $"/api/registers/{registerId}/fiscal/yearly-receipts/{transactionId}/checked";

    private async Task<JsonElement> FiscalAsync(Guid registerId)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"/api/registers/{registerId}/fiscal");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    [Fact]
    public async Task AnUncheckedYearlyReceipt_RaisesTheWarning_UntilItIsStamped_AndTheStampIsIdempotent()
    {
        var (registerId, yearly, _) = await SeedAsync();
        Assert.Contains("yearlyReceiptUnchecked", (await FiscalAsync(registerId)).GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));

        using var client = _factory.CreateClientAs(Caller.Admin);
        using var first = await client.PutAsync(Url(registerId, yearly), content: null);
        using var second = await client.PutAsync(Url(registerId, yearly), content: null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var body = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.DoesNotContain("yearlyReceiptUnchecked", body.RootElement.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        var stamp = Assert.Single(body.RootElement.GetProperty("yearlyReceipts").EnumerateArray()).GetProperty("checked");
        Assert.False(string.IsNullOrWhiteSpace(stamp.GetProperty("by").GetString()));
        using var again = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(stamp.GetProperty("at").GetString(), Assert.Single(again.RootElement.GetProperty("yearlyReceipts").EnumerateArray()).GetProperty("checked").GetProperty("at").GetString());
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM HistoryEntries WHERE EntityId = @r AND Changes LIKE '%yearlyReceiptChecked%'", ("@r", registerId)));
    }

    [Fact]
    public async Task ATransactionThatIsNoYearlyReceiptOfTheRegister_Is404()
    {
        var (registerId, yearly, monthly) = await SeedAsync();
        var (otherRegister, _, _) = await SeedAsync();
        using var client = _factory.CreateClientAs(Caller.Admin);

        using var notYearly = await client.PutAsync(Url(registerId, monthly), content: null);
        using var foreign = await client.PutAsync(Url(otherRegister, yearly), content: null);
        using var unknown = await client.PutAsync(Url(registerId, Guid.NewGuid()), content: null);

        Assert.Equal(HttpStatusCode.NotFound, notYearly.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task OnlyTheAdminMayStamp()
    {
        var (registerId, yearly, _) = await SeedAsync();

        using var user = await _factory.CreateClientAs(Caller.User).PutAsync(Url(registerId, yearly), content: null);
        using var anonymous = await _factory.CreateClientAs(Caller.Anonymous).PutAsync(Url(registerId, yearly), content: null);

        Assert.Equal(HttpStatusCode.Forbidden, user.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
