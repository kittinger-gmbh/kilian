using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Shared helpers of the sale tests: a register on its own location with an asset account (<see cref="SeedRegisterAsync"/>), articles on
/// proceeds accounts with a tax rate (<see cref="SeedArticleAsync"/>), sale documents as JSON (<c>SaleInput</c> of contracts/openapi.yaml)
/// and the requests of <c>POST /api/pos/registers/{id}/sales</c>.
/// </summary>
internal sealed class SaleApi(KilianFactory factory)
{
    /// <summary>The body limit of the sale endpoint (contract: 413 above 64 KB).</summary>
    public const int BodyLimitBytes = 64 * 1024;

    private static int _assetNumber = 2100;
    private static int _proceedsNumber = 4100;
    // Far from the 4000s the category tests count through, which share a database with a test that sells commission goods.
    private static int _commissionProceedsNumber = 4900;

    /// <summary>A register with its location and asset account (ids).</summary>
    public sealed record PosSetup(Guid RegisterId, Guid LocationId, Guid AssetAccountId);

    public KilianFactory Factory => factory;

    public static string SalesUrl(Guid registerId) => $"/api/pos/registers/{registerId}/sales";

    public static string TransactionUrl(Guid registerId, Guid transactionId) => $"/api/pos/registers/{registerId}/transactions/{transactionId}";

    public static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    /// <summary>An active register on a new location, with an asset account (2100 and up) and a zero balance.</summary>
    public static async Task<PosSetup> SeedRegisterAsync(KilianFactory factory)
    {
        var location = await PosTestData.SeedLocationAsync(factory, UniqueName("Lager"));
        var asset = await PosTestData.SeedAssetAccountAsync(factory, (short)Interlocked.Increment(ref _assetNumber));
        var register = await PosTestData.SeedFiscalizedRegisterAsync(factory, location, asset, UniqueName("Kasse"));
        return new PosSetup(register, location, asset);
    }

    /// <summary>An active article (selling price 9,90 euros) in a category on a new proceeds account with the given tax rate.</summary>
    public static async Task<Guid> SeedArticleAsync(KilianFactory factory, decimal taxPercent, string? name = null)
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(factory, taxPercent);
        var account = await PosTestData.SeedProceedsAccountAsync(factory, (short)Interlocked.Increment(ref _proceedsNumber), taxRate);
        return await PosTestData.SeedArticleAsync(factory, account, name ?? UniqueName("Artikel"));
    }

    /// <summary>
    /// An active commission article (feature 017) without stored prices, in a new commission subcategory on a proceeds account with 20 %
    /// (a Verrechnungskonto cannot be signed before US5).
    /// </summary>
    public static async Task<Guid> SeedCommissionArticleAsync(KilianFactory factory, string? name = null)
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(factory, 20m);
        var account = await PosTestData.SeedProceedsAccountAsync(factory, (short)Interlocked.Increment(ref _commissionProceedsNumber), taxRate);
        var category = await PosTestData.SeedCommissionCategoryAsync(factory, account);
        return await PosTestData.SeedCommissionArticleAsync(factory, category, name ?? UniqueName("Karten"));
    }

    /// <summary>
    /// Records a cash sale as User and returns the transaction's id. The factory's clock stands still, so it is moved first: each sale and
    /// cancellation gets its own effective time.
    /// </summary>
    public async Task<Guid> SellAsync(Guid registerId, params JsonObject[] lines)
    {
        factory.Time.Advance(TimeSpan.FromSeconds(1));
        var id = Guid.CreateVersion7();
        using var client = As(Caller.User);
        using var response = await RecordAsync(client, registerId, Sale(id, lines));
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return id;
    }

    /// <summary>Cancels a sale as User.</summary>
    public async Task CancelAsync(Guid registerId, Guid saleId)
    {
        factory.Time.Advance(TimeSpan.FromSeconds(1));
        using var client = As(Caller.User);
        using var response = await client.PostAsync(
            $"{TransactionUrl(registerId, saleId)}/cancel",
            Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>The tax rate id of the percentage (created when missing).</summary>
    public static Task<Guid> TaxRateIdAsync(KilianFactory factory, decimal percent) => PosTestData.SeedTaxRateAsync(factory, percent);

    /// <summary>A line of a sale request; a negative <paramref name="count"/> makes a return line.</summary>
    public static JsonObject Line(Guid articleId, decimal count, decimal unitPrice, decimal? lineDiscount = null, string? ean = null)
    {
        var line = new JsonObject
        {
            ["articleId"] = articleId.ToString(),
            ["count"] = JsonValue.Create(count),
            ["unitPrice"] = JsonValue.Create(unitPrice),
        };
        if (lineDiscount is { } discount)
        {
            line["lineDiscount"] = JsonValue.Create(discount);
        }

        if (ean is not null)
        {
            line["ean"] = ean;
        }

        return line;
    }

    /// <summary>A cash sale request with the given lines and client-generated id (no given amount, no discount).</summary>
    public static JsonObject Sale(Guid id, params JsonObject[] lines) => new()
    {
        ["id"] = id.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
        ["paymentMethod"] = "cash",
    };

    /// <summary>Adds the amount handed over to a sale request.</summary>
    public static JsonObject WithGiven(JsonObject sale, decimal given)
    {
        sale["given"] = JsonValue.Create(given);
        return sale;
    }

    public static StringContent Content(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    /// <summary>Posts a sale request to the register.</summary>
    public static Task<HttpResponseMessage> RecordAsync(HttpClient client, Guid registerId, JsonNode body) =>
        client.PostAsync(SalesUrl(registerId), Content(body));

    /// <summary>A client of the given caller, from the factory.</summary>
    public HttpClient As(Caller caller) => factory.CreateClientAs(caller);
}
