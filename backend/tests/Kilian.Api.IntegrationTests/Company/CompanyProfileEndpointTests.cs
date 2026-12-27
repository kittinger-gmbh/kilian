using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Company;

/// <summary>
/// <c>GET</c> and <c>PUT /api/company-profile</c> and <c>POST /api/company-profile/receipt-preview</c> (feature 012, US4, T024; data-model
/// "CompanyProfile", contracts/openapi.yaml, FR-034, FR-035). Validation is asserted on error codes only, never on texts.
/// </summary>
/// <remarks>
/// Each test runs on its own database (a new factory per test), so the singleton profile starts empty in every test.
/// Validation codes the implementation must produce, per field (<c>errors.&lt;field&gt;</c>): <c>required</c>, <c>tooLong</c>,
/// <c>invalidFormat</c> (postal code, VAT ID, e-mail), <c>tooManyLines</c> (name, header and footer text), and for the logo <c>invalidPbm</c>
/// and <c>logoTooLarge</c> (the codes of <c>Pbm</c>).
/// </remarks>
public sealed class CompanyProfileEndpointTests : IDisposable
{
    private const string Url = "/api/company-profile";
    private const string PreviewUrl = "/api/company-profile/receipt-preview";
    private const int CompanyProfileHistoryType = (int)Kilian.Api.History.HistoryEntityType.CompanyProfile;
    private const byte CreatedEvent = 0; // HistoryEvent.Created
    private const byte ChangedEvent = 1; // HistoryEvent.Changed

    private readonly KilianFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    /// <summary>A complete, valid Austrian company profile (no logo).</summary>
    private static JsonObject ValidInput() => new()
    {
        ["name"] = "Kaffeehaus Beispiel GmbH",
        ["street"] = "Hauptplatz 1",
        ["postalCode"] = "1010",
        ["town"] = "Wien",
        ["country"] = "Österreich",
        ["vatId"] = "ATU12345678",
        ["phone"] = "+43 1 234567",
        ["email"] = "office@example.at",
        ["website"] = "example.at",
        ["headerText"] = "Danke für Ihren Besuch",
        ["footerText"] = "Bitte beehren Sie uns bald wieder",
    };

    /// <summary>A binary PBM (<c>P4</c>) of <paramref name="width"/> x <paramref name="height"/> pixels with a checker pattern.</summary>
    private static byte[] Pbm(int width, int height, int extraBytes = 0)
    {
        var header = Encoding.ASCII.GetBytes($"P4\n{width} {height}\n");
        var rowBytes = (width + 7) / 8;
        var raster = new byte[rowBytes * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if ((x + y) % 3 == 0)
                {
                    raster[y * rowBytes + x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }
        }

        return [.. header, .. raster, .. new byte[extraBytes]];
    }

    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes);

    private async Task<long> Scalar(string sql)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private Task<long> ProfileRows() => Scalar("SELECT COUNT_BIG(*) FROM CompanyProfile");

    private Task<long> VersionRows() => Scalar("SELECT COUNT_BIG(*) FROM CompanyProfileVersions");

    private Task<long> HistoryRows() =>
        Scalar($"SELECT COUNT_BIG(*) FROM HistoryEntries WHERE EntityType = {CompanyProfileHistoryType}");

    private Task<long> LogoRows() => Scalar("SELECT COUNT_BIG(*) FROM CompanyProfile WHERE Id = 1 AND LogoPbm IS NOT NULL");

    /// <summary>Nothing stored: no profile row, no version, no history entry.</summary>
    private async Task AssertNothingStored()
    {
        Assert.Equal(0, await ProfileRows());
        Assert.Equal(0, await VersionRows());
        Assert.Equal(0, await HistoryRows());
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, JsonNode body, string? ifMatch = null, string? ifNoneMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Url) { Content = Json(body) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        return client.SendAsync(request);
    }

    /// <summary>The first save of a profile, which needs <c>If-None-Match: *</c>; returns the new ETag.</summary>
    private async Task<string> FirstSave(HttpClient client, JsonNode? body = null)
    {
        var response = await Put(client, body ?? ValidInput(), ifNoneMatch: "*");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    [Fact]
    public async Task Get_BeforeFirstSave_ReturnsEmptyFields_AndNoETag()
    {
        using var client = Admin();

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        var json = await ReadJson(response);
        Assert.Equal("", json.GetProperty("name").GetString());
        Assert.Equal("", json.GetProperty("street").GetString());
        Assert.Equal("", json.GetProperty("postalCode").GetString());
        Assert.Equal("", json.GetProperty("town").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("vatId").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("logoWidth").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("logoHeight").ValueKind);
        Assert.False(json.GetProperty("complete").GetBoolean());
        await AssertNothingStored();
    }

    [Fact]
    public async Task FirstSave_WithIfNoneMatchStar_Returns200WithETag_AndRoundTrips()
    {
        using var client = Admin();

        var response = await Put(client, ValidInput(), ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var etag = response.Headers.ETag;
        Assert.NotNull(etag);
        Assert.False(etag.IsWeak);
        var json = await ReadJson(response);
        Assert.Equal("Kaffeehaus Beispiel GmbH", json.GetProperty("name").GetString());
        Assert.Equal("ATU12345678", json.GetProperty("vatId").GetString());
        Assert.True(json.GetProperty("complete").GetBoolean());

        var current = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(etag.Tag, current.Headers.ETag!.Tag);
        Assert.Equal("Hauptplatz 1", (await ReadJson(current)).GetProperty("street").GetString());
    }

    [Fact]
    public async Task FirstSave_WithoutIfNoneMatch_Returns428_AndStoresNothing()
    {
        using var client = Admin();

        var response = await Put(client, ValidInput());

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        await AssertNothingStored();
    }

    [Fact]
    public async Task SecondSave_WithoutIfMatch_Returns428_AndKeepsTheData()
    {
        using var client = Admin();
        await FirstSave(client);
        var changed = ValidInput();
        changed["name"] = "Ohne Vorbedingung";

        var response = await Put(client, changed);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.Equal(1, await VersionRows());
        Assert.Equal(1, await HistoryRows());
    }

    [Fact]
    public async Task SecondSave_WithCurrentETag_Returns200_WithNewETag()
    {
        using var client = Admin();
        var etag = await FirstSave(client);
        var changed = ValidInput();
        changed["name"] = "Neuer Name";

        var response = await Put(client, changed, ifMatch: etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        Assert.Equal("Neuer Name", (await ReadJson(response)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task SecondSave_WithStaleETag_Returns412_AndChangesNothing()
    {
        using var client = Admin();
        var etag = await FirstSave(client);
        var current = ValidInput();
        current["name"] = "Zwischenstand";
        var saved = await Put(client, current, ifMatch: etag);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var stale = ValidInput();
        stale["name"] = "Veraltet";
        var response = await Put(client, stale, ifMatch: etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(2, await VersionRows());
        Assert.Equal(2, await HistoryRows());
        var json = await ReadJson(await client.GetAsync(Url));
        Assert.Equal("Zwischenstand", json.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("name", "", "required")]
    [InlineData("name", "__101__", "tooLong")]
    [InlineData("name", "Zeile 1\nZeile 2\nZeile 3", "tooManyLines")]
    [InlineData("street", null, "required")]
    [InlineData("street", "", "required")]
    [InlineData("postalCode", "", "required")]
    [InlineData("postalCode", "123", "invalidFormat")]
    [InlineData("postalCode", "12345", "invalidFormat")]
    [InlineData("postalCode", "12a4", "invalidFormat")]
    [InlineData("town", null, "required")]
    [InlineData("town", "", "required")]
    [InlineData("vatId", "ATU1234567", "invalidFormat")]
    [InlineData("vatId", "ATU123456789", "invalidFormat")]
    [InlineData("vatId", "atu12345678", "invalidFormat")]
    [InlineData("vatId", "DE123456789", "invalidFormat")]
    [InlineData("email", "keine-adresse", "invalidFormat")]
    [InlineData("headerText", "__201__", "tooLong")]
    [InlineData("footerText", "__201__", "tooLong")]
    [InlineData("headerText", "Zeile 1\nZeile 2\nZeile 3\nZeile 4\nZeile 5", "tooManyLines")]
    [InlineData("footerText", "Zeile 1\nZeile 2\nZeile 3\nZeile 4\nZeile 5", "tooManyLines")]
    public async Task Save_InvalidField_Returns400WithErrorCode_AndStoresNothing(string field, string? value, string code)
    {
        using var client = Admin();
        var body = ValidInput();
        body[field] = value switch
        {
            "__101__" => new string('a', 101),
            "__201__" => new string('a', 201),
            _ => value,
        };

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), field));
        await AssertNothingStored();
    }

    [Fact]
    public async Task Save_NameOf100Characters_AndHeaderOf4Lines_AreAccepted()
    {
        using var client = Admin();
        var body = ValidInput();
        body["name"] = new string('n', 100);
        body["footerText"] = "Zeile 1\nZeile 2\nZeile 3\nZeile 4";

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Save_NameOf2Lines_IsAccepted_WithNormalisedLineBreak()
    {
        using var client = Admin();
        var body = ValidInput();
        body["name"] = "Kaffeehaus Beispiel\r\nInh. Erika Muster";

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Kaffeehaus Beispiel\nInh. Erika Muster", (await ReadJson(response)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Save_ForeignCountry_AcceptsAnyPostalCodeAndForeignVatId()
    {
        using var client = Admin();
        var body = ValidInput();
        body["country"] = "Deutschland";
        body["postalCode"] = "10115";
        body["vatId"] = "DE123456789";

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Save_EachSave_InsertsVersionRow_AndHistoryEntry()
    {
        using var client = Admin();
        var etag = await FirstSave(client);
        Assert.Equal(1, await VersionRows());
        Assert.Equal(1, await HistoryRows());

        var second = ValidInput();
        second["name"] = "Zweite Fassung";
        var response = await Put(client, second, ifMatch: etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, await VersionRows());
        Assert.Equal(2, await HistoryRows());
        // The profile points at the newest version, and the older version keeps its own data.
        Assert.Equal(1, await Scalar("""
            SELECT COUNT_BIG(*)
            FROM CompanyProfile c
            JOIN CompanyProfileVersions v ON v.Id = c.CurrentVersionId
            WHERE c.Id = 1 AND v.Name = N'Zweite Fassung'
            """));
        Assert.Equal(1, await Scalar("SELECT COUNT_BIG(*) FROM CompanyProfileVersions WHERE Name = N'Kaffeehaus Beispiel GmbH'"));
    }

    [Fact]
    public async Task Save_HistoryEntries_AreCreatedThenChanged()
    {
        using var client = Admin();
        var etag = await FirstSave(client);
        var second = ValidInput();
        second["name"] = "Geändert";
        Assert.Equal(HttpStatusCode.OK, (await Put(client, second, ifMatch: etag)).StatusCode);

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Event FROM HistoryEntries WHERE EntityType = {CompanyProfileHistoryType} ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync();
        var events = new List<byte>();
        while (await reader.ReadAsync())
        {
            events.Add(reader.GetByte(0));
        }

        Assert.Equal([CreatedEvent, ChangedEvent], events);
    }

    [Fact]
    public async Task Save_LogoOmitted_KeepsTheLogo()
    {
        using var client = Admin();
        var withLogo = ValidInput();
        withLogo["logo"] = Base64(Pbm(576, 200));
        var etag = await FirstSave(client, withLogo);
        Assert.Equal(1, await LogoRows());

        var withoutLogoKey = ValidInput();
        withoutLogoKey["name"] = "Logo bleibt";
        var response = await Put(client, withoutLogoKey, ifMatch: etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await LogoRows());
        var json = await ReadJson(await client.GetAsync(Url));
        Assert.Equal(576, json.GetProperty("logoWidth").GetInt32());
        Assert.Equal(200, json.GetProperty("logoHeight").GetInt32());
    }

    [Fact]
    public async Task Save_LogoNull_RemovesTheLogo()
    {
        using var client = Admin();
        var withLogo = ValidInput();
        withLogo["logo"] = Base64(Pbm(100, 50));
        var etag = await FirstSave(client, withLogo);

        var removal = ValidInput();
        removal["logo"] = null;
        var response = await Put(client, removal, ifMatch: etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await LogoRows());
        var json = await ReadJson(await client.GetAsync(Url));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("logoWidth").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("logoHeight").ValueKind);
    }

    [Fact]
    public async Task Save_LogoOf576x200_IsAccepted_AndReportsItsSize()
    {
        using var client = Admin();
        var body = ValidInput();
        body["logo"] = Base64(Pbm(576, 200));

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(576, json.GetProperty("logoWidth").GetInt32());
        Assert.Equal(200, json.GetProperty("logoHeight").GetInt32());
    }

    [Theory]
    [InlineData("not a pbm at all")]
    [InlineData("P5\n8 8\n\0\0\0\0\0\0\0\0")]
    [InlineData("P4\n16 16\n\0\0")]
    public async Task Save_InvalidLogoBytes_Returns400InvalidPbm_AndStoresNothing(string content)
    {
        using var client = Admin();
        var body = ValidInput();
        body["logo"] = Base64(Encoding.ASCII.GetBytes(content));

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidPbm"], Errors(await ReadJson(response), "logo"));
        await AssertNothingStored();
    }

    [Theory]
    [InlineData(577, 100)]
    [InlineData(100, 201)]
    public async Task Save_LogoLargerThan576x200_Returns400LogoTooLarge(int width, int height)
    {
        using var client = Admin();
        var body = ValidInput();
        body["logo"] = Base64(Pbm(width, height));

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["logoTooLarge"], Errors(await ReadJson(response), "logo"));
        await AssertNothingStored();
    }

    [Fact]
    public async Task Save_LogoFileAbove16000Bytes_Returns400LogoTooLarge()
    {
        using var client = Admin();
        var body = ValidInput();
        body["logo"] = Base64(Pbm(576, 200, extraBytes: 2_000));

        var response = await Put(client, body, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["logoTooLarge"], Errors(await ReadJson(response), "logo"));
        await AssertNothingStored();
    }

    [Fact]
    public async Task Get_AsUser_Returns403()
    {
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.GetAsync(Url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Put_AsUser_Returns403_AndStoresNothing()
    {
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await Put(user, ValidInput(), ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Preview_AsUser_Returns403()
    {
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.PostAsync(PreviewUrl, Json(ValidInput()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Preview_ReturnsPng576PxWide_AndStoresNothing()
    {
        using var client = Admin();
        var body = ValidInput();
        body["logo"] = Base64(Pbm(576, 200));

        var response = await client.PostAsync(PreviewUrl, Json(body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        var png = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        // IHDR width is the four bytes after the chunk length and type, big-endian.
        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        Assert.Equal(576, width);
        await AssertNothingStored();
    }

    [Fact]
    public async Task Preview_WithoutLogo_ReturnsPng576PxWide()
    {
        using var client = Admin();

        var response = await client.PostAsync(PreviewUrl, Json(ValidInput()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        var png = await response.Content.ReadAsByteArrayAsync();
        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        Assert.Equal(576, width);
    }

    [Fact]
    public async Task Preview_WithInvalidData_Returns400RequiredCode_AndStoresNothing()
    {
        using var client = Admin();
        var body = ValidInput();
        body["name"] = "";

        var response = await client.PostAsync(PreviewUrl, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "name"));
        await AssertNothingStored();
    }
}
