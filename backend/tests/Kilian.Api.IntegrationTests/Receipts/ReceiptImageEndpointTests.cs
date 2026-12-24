using System.Buffers.Binary;
using System.Net;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Receipts;

/// <summary>
/// <c>GET /api/pos/registers/{id}/transactions/{transactionId}/receipt</c> (feature 012, T078; contract <c>getReceiptImage</c>): the receipt of a
/// transaction as it was or would be printed as the original, a PNG 576 px wide, for "Beleg anzeigen" in the transaction details and the check of the
/// start receipt. Permission <c>pos.sell</c>; a transaction of another register, a transaction without fiscal receipt and an unknown id are 404.
/// </summary>
public sealed class ReceiptImageEndpointTests : IClassFixture<KilianFactory>
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly KilianFactory _factory;

    public ReceiptImageEndpointTests(KilianFactory factory) => _factory = factory;

    private static string Url(Guid registerId, Guid transactionId) => $"/api/pos/registers/{registerId}/transactions/{transactionId}/receipt";

    private async Task<(SaleApi.PosSetup Setup, Guid SaleId)> SellAsync()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        var saleId = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(saleId, SaleApi.Line(article, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (setup, saleId);
    }

    private static (int Width, int Height) PngSize(byte[] png) =>
        (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));

    [Fact]
    public async Task ASale_AnswersAPng576PixelsWide()
    {
        var (setup, saleId) = await SellAsync();
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync(Url(setup.RegisterId, saleId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        var png = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(PngSignature, png.AsSpan(0, 8).ToArray());
        var (width, height) = PngSize(png);
        Assert.Equal(576, width);
        Assert.True(height > 200);
    }

    [Fact]
    public async Task TheImageIsTheSameEveryTime()
    {
        var (setup, saleId) = await SellAsync();
        using var client = _factory.CreateClientAs(Caller.User);

        var first = await (await client.GetAsync(Url(setup.RegisterId, saleId))).Content.ReadAsByteArrayAsync();
        var second = await (await client.GetAsync(Url(setup.RegisterId, saleId))).Content.ReadAsByteArrayAsync();

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task ATransactionOfAnotherRegister_IsNotFound()
    {
        var (_, saleId) = await SellAsync();
        var other = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync(Url(other.RegisterId, saleId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AnUnknownTransaction_IsNotFound()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync(Url(setup.RegisterId, Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ATransactionWithoutAFiscalReceipt_IsNotFound()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var dayId = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory));
        var transactionId = await FiscalTestData.InsertTransactionAsync(_factory, setup.RegisterId, 1, 3, dayId, 5m);
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync(Url(setup.RegisterId, transactionId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task NeedsThePermissionToSell(Caller caller, HttpStatusCode expected)
    {
        var (setup, saleId) = await SellAsync();
        using var client = _factory.CreateClientAs(caller);

        using var response = await client.GetAsync(Url(setup.RegisterId, saleId));

        Assert.Equal(expected, response.StatusCode);
    }
}
