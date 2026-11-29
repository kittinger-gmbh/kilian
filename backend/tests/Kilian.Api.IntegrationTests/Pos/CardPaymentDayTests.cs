using System.Net;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The business day of a card payment (feature 013, research R5): starting a payment never begins a day (a refused start would leave an open
/// day without sales that demands a closing after midnight); the sale is recorded on the day that was open at start, or, when there was
/// none, on today's day, which is begun when the payment settles.
/// </summary>
public sealed class CardPaymentDayTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentDayTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private Task<int> DayRows(Guid registerId) =>
        _api.Scalar<int>("SELECT COUNT(*) FROM RegisterDays WHERE RegisterId = @r", ("@r", registerId));

    [Fact]
    public async Task ARefusedStart_OnARegisterWithoutAnOpenDay_LeavesNoDayBehind()
    {
        var setup = await _api.SeedAsync();
        _api.Fake.UpdateReader(setup.ReaderId, "OFFLINE", null, null);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.00m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("terminalOffline", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(0, await DayRows(setup.RegisterId));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM RegisterStates WHERE RegisterId = @r AND OpenDayId IS NOT NULL", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AStart_WithoutAnOpenDay_StoresNoDay_AndTheSettledSaleBeginsTodaysDay()
    {
        var setup = await _api.SeedAsync();
        var started = await _api.StartOkAsync(setup, 47.00m);
        var paymentId = started.GetProperty("id").GetGuid();

        Assert.Equal(0, await DayRows(setup.RegisterId));
        Assert.Equal(DBNull.Value, await _api.Scalar<object>("SELECT DayId FROM CardPayments WHERE Id = @id", ("@id", paymentId)));

        _api.Advance(TimeSpan.FromSeconds(2));
        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(1, await DayRows(setup.RegisterId));
        var today = PosTestData.Today(_factory);
        Assert.Equal(today.ToDateTime(TimeOnly.MinValue), await _api.Scalar<DateTime>("SELECT [Date] FROM RegisterDays WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        var dayId = await _api.Scalar<Guid>("SELECT Id FROM RegisterDays WHERE RegisterId = @r", ("@r", setup.RegisterId));
        Assert.Equal(dayId, await _api.Scalar<Guid>("SELECT DayId FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(dayId, await _api.Scalar<Guid>("SELECT OpenDayId FROM RegisterStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task APaymentStartedBeforeMidnightWithoutADay_SettledAfterMidnight_BeginsTheNewDay()
    {
        var setup = await _api.SeedAsync();
        _api.Advance(TimeSpan.FromHours(13) + TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(7)); // 23:56 in Vienna
        var startDate = PosTestData.Today(_factory);
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(TimeSpan.FromMinutes(10));

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(startDate.AddDays(1).ToString("yyyy-MM-dd"), json.GetProperty("sale").GetProperty("businessDay").GetString());
        Assert.Equal(1, await DayRows(setup.RegisterId));
    }

    [Fact]
    public async Task AStart_WithAnOpenDay_StoresIt_AndTheSaleIsRecordedOnIt()
    {
        var setup = await _api.SeedAsync();
        var day = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory));
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, day);
        var started = await _api.StartOkAsync(setup, 47.00m);
        Assert.Equal(day, await _api.Scalar<Guid>("SELECT DayId FROM CardPayments WHERE Id = @id", ("@id", started.GetProperty("id").GetGuid())));

        _api.Advance(TimeSpan.FromSeconds(2));
        await _api.PollAsync(setup.RegisterId);

        Assert.Equal(1, await DayRows(setup.RegisterId));
        Assert.Equal(day, await _api.Scalar<Guid>("SELECT DayId FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }
}
