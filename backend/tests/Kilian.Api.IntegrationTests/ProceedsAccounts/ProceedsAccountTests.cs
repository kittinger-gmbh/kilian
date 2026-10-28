using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.ProceedsAccounts;

/// <summary>Proceeds-account list, create, get, update, active and delete (US2; data-model.md, research R3, R4, R5, R7).</summary>
public sealed class ProceedsAccountTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/proceeds-accounts";
    private const string RatesUrl = "/api/tax-rates";
    private const byte AccountType = 2; // HistoryEntityType.ProceedsAccount

    private static int _number = 4000;
    private static int _rate = 3000;

    private readonly KilianFactory _factory;

    public ProceedsAccountTests(KilianFactory factory) => _factory = factory;

    private sealed record Rate(Guid Id, decimal Percentage, string ETag);

    private sealed record Account(Guid Id, short Number, string Name, Guid TaxRateId, string ETag);

    private static short UniqueNumber() => (short)(4100 + Interlocked.Increment(ref _number) % 300);

    private static string UniqueName() => $"Konto {Guid.NewGuid():N}";

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static Task<HttpResponseMessage> SetActive(HttpClient client, string url, bool isActive, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{url}/active", ifMatch, Json(isActive ? "{\"isActive\":true}" : "{\"isActive\":false}")));

    private static Task<HttpResponseMessage> Rename(HttpClient client, Guid id, string body, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, Json(body)));

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", ifMatch));

    private async Task<Rate> CreateRate(HttpClient client, bool active = true)
    {
        var percentage = 1m + Interlocked.Increment(ref _rate) % 8000 / 100m;
        var response = await client.PostAsJsonAsync(RatesUrl, new { percentage });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        var rate = new Rate(json.GetProperty("id").GetGuid(), percentage, response.Headers.ETag!.Tag);
        if (!active)
        {
            var off = await SetActive(client, $"{RatesUrl}/{rate.Id}", false, rate.ETag);
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            rate = rate with { ETag = off.Headers.ETag!.Tag };
        }

        return rate;
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, object body) => client.PostAsJsonAsync(Url, body);

    private async Task<Account> CreateAccount(HttpClient client, Guid? taxRateId = null, short? number = null, string? name = null)
    {
        taxRateId ??= (await CreateRate(client)).Id;
        number ??= UniqueNumber();
        name ??= UniqueName();
        var response = await Post(client, new { accountNumber = number, name, taxRateId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Account(json.GetProperty("id").GetGuid(), number.Value, name, taxRateId.Value, response.Headers.ETag!.Tag);
    }

    private async Task<T> Scalar<T>(string sql, Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private Task<int> HistoryCount(Guid id) =>
        Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {AccountType} AND EntityId = @id", id);

    private Task<int> AccountCount(Guid id) => Scalar<int>("SELECT COUNT(*) FROM ProceedsAccounts WHERE Id = @id", id);

    private async Task InsertCategory(Guid accountId, string? name = null)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES (@id, @name, NULL, @account, 1)";
        command.Parameters.AddWithValue("@id", Guid.NewGuid());
        command.Parameters.AddWithValue("@name", name ?? $"Kategorie {Guid.NewGuid():N}");
        command.Parameters.AddWithValue("@account", accountId);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<JsonElement> History(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static string[] Events(JsonElement history) =>
        history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray();

    // ---- POST ----

    [Fact]
    public async Task Create_Returns201WithLocationETagAndAnActiveAccount()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        var number = UniqueNumber();
        var name = UniqueName();

        var response = await Post(client, new { accountNumber = number, name = $"  {name}  ", taxRateId = rate.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal($"/api/proceeds-accounts/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal(number, json.GetProperty("accountNumber").GetInt32());
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        Assert.Equal(0, json.GetProperty("categoryCount").GetInt32());
        var taxRate = json.GetProperty("taxRate");
        Assert.Equal(rate.Id, taxRate.GetProperty("id").GetGuid());
        Assert.Equal(rate.Percentage, taxRate.GetProperty("percentage").GetDecimal());
        Assert.True(taxRate.GetProperty("isActive").GetBoolean());
        Assert.Matches("^\"[0-9A-F]{16}\"$", response.Headers.ETag!.Tag);
        Assert.Equal(response.Headers.ETag.Tag, json.GetProperty("etag").GetString());
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Create_WritesOneCreatedEntry_WithNumberNameTaxRateAndIsActive()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var entry = Assert.Single((await History(client, account.Id)).EnumerateArray().ToArray());

        Assert.Equal("Created", entry.GetProperty("event").GetString());
        var changes = entry.GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["accountNumber", "name", "taxRate", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal(account.Number, changes[0].GetProperty("new").GetInt32());
        Assert.Equal(account.Name, changes[1].GetProperty("new").GetString());
        Assert.Equal(account.TaxRateId, changes[2].GetProperty("new").GetProperty("id").GetGuid());
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
    }

    [Theory]
    [InlineData("{}", "accountNumber", "required")]
    [InlineData("{\"accountNumber\":4020.5}", "accountNumber", "invalidFormat")]
    [InlineData("{\"accountNumber\":3999}", "accountNumber", "outOfRange")]
    [InlineData("{\"accountNumber\":5000}", "accountNumber", "outOfRange")]
    [InlineData("{\"accountNumber\":4020}", "name", "required")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"   \"}", "name", "required")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"a\\u0001\"}", "name", "invalidCharacters")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"x\"}", "taxRateId", "required")]
    public async Task Create_InvalidInput_Returns400WithCode_AndSavesNothing(string body, string field, string code)
    {
        using var client = Admin();
        var before = (await ReadJson(await client.GetAsync(Url))).GetArrayLength();

        var response = await client.PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), field));
        Assert.Equal(before, (await ReadJson(await client.GetAsync(Url))).GetArrayLength());
    }

    [Fact]
    public async Task Create_NameOfOver100Characters_Returns400TooLong()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        var response = await Post(client, new { accountNumber = UniqueNumber(), name = new string('a', 101), taxRateId = rate.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "name"));
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("not json")]
    public async Task Create_BodyThatIsNotAnObject_Returns400InvalidBody(string body)
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidBody"], Errors(await ReadJson(response), ""));
    }

    [Fact]
    public async Task Create_WithOtherContentType_Returns415()
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, new StringContent("{}", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithUnknownTaxRate_Returns409NotFoundAtTheField_AndSavesNothing()
    {
        using var client = Admin();
        var number = UniqueNumber();

        var response = await Post(client, new { accountNumber = number, name = UniqueName(), taxRateId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "taxRateId"));
        var accounts = await ReadJson(await client.GetAsync(Url));
        Assert.DoesNotContain(accounts.EnumerateArray(), a => a.GetProperty("accountNumber").GetInt32() == number);
    }

    [Fact]
    public async Task Create_WithADeactivatedTaxRate_Returns409InactiveAtTheField_AndSavesNothing()
    {
        using var client = Admin();
        var rate = await CreateRate(client, active: false);
        var number = UniqueNumber();

        var response = await Post(client, new { accountNumber = number, name = UniqueName(), taxRateId = rate.Id });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "taxRateId"));
        var accounts = await ReadJson(await client.GetAsync(Url));
        Assert.DoesNotContain(accounts.EnumerateArray(), a => a.GetProperty("accountNumber").GetInt32() == number);
    }

    [Fact]
    public async Task Create_DuplicateNumber_Returns409_AlsoAgainstADeactivatedAccount_AndWritesNoEntry()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var active = await Post(client, new { accountNumber = account.Number, name = UniqueName(), taxRateId = account.TaxRateId });

        Assert.Equal(HttpStatusCode.Conflict, active.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(active), "accountNumber"));

        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, $"{Url}/{account.Id}", false, account.ETag)).StatusCode);

        var inactive = await Post(client, new { accountNumber = account.Number, name = UniqueName(), taxRateId = account.TaxRateId });

        Assert.Equal(HttpStatusCode.Conflict, inactive.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(inactive), "accountNumber"));
        Assert.Equal(2, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task Create_DuplicateName_IgnoresCapitalisationAndSurroundingSpaces_AlsoForDeactivatedAccounts()
    {
        using var client = Admin();
        var name = $"Erlöse 20 % {Guid.NewGuid():N}";
        var account = await CreateAccount(client, name: name);

        foreach (var variant in new[] { name.ToUpperInvariant(), $" {name} ", name })
        {
            var response = await Post(client, new { accountNumber = UniqueNumber(), name = variant, taxRateId = account.TaxRateId });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        }

        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, $"{Url}/{account.Id}", false, account.ETag)).StatusCode);
        var again = await Post(client, new { accountNumber = UniqueNumber(), name = name.ToLowerInvariant(), taxRateId = account.TaxRateId });

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(again), "name"));
    }

    [Fact]
    public async Task Create_DuplicateNumberAndName_ReportsBothFields()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await Post(client, new { accountNumber = account.Number, name = account.Name, taxRateId = account.TaxRateId });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["duplicate"], Errors(problem, "accountNumber"));
        Assert.Equal(["duplicate"], Errors(problem, "name"));
    }

    // ---- GET list / item ----

    [Fact]
    public async Task List_IsSortedByNumber_WithTaxRateRefCategoryCountAndETag()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        var high = await CreateAccount(client, rate.Id, 4990);
        var low = await CreateAccount(client, rate.Id, 4005);
        var mid = await CreateAccount(client, rate.Id, 4500);
        await InsertCategory(mid.Id);
        await InsertCategory(mid.Id);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, $"{RatesUrl}/{rate.Id}", false, rate.ETag)).StatusCode);

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ReadJson(response)).EnumerateArray().ToArray();
        var numbers = items.Select(i => i.GetProperty("accountNumber").GetInt32()).ToArray();
        Assert.Equal(numbers.Order(), numbers);
        var ids = items.Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.True(ids.IndexOf(low.Id) < ids.IndexOf(mid.Id) && ids.IndexOf(mid.Id) < ids.IndexOf(high.Id));
        var midItem = items.Single(i => i.GetProperty("id").GetGuid() == mid.Id);
        Assert.Equal(2, midItem.GetProperty("categoryCount").GetInt32());
        Assert.Equal(mid.ETag, midItem.GetProperty("etag").GetString());
        var taxRate = midItem.GetProperty("taxRate");
        Assert.Equal(rate.Id, taxRate.GetProperty("id").GetGuid());
        Assert.Equal(rate.Percentage, taxRate.GetProperty("percentage").GetDecimal());
        Assert.False(taxRate.GetProperty("isActive").GetBoolean());
        Assert.Equal(0, items.Single(i => i.GetProperty("id").GetGuid() == low.Id).GetProperty("categoryCount").GetInt32());
    }

    [Fact]
    public async Task Get_ReturnsTheAccountWithETag_AndUnknownIdIs404()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await client.GetAsync($"{Url}/{account.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(account.ETag, response.Headers.ETag!.Tag);
        var json = await ReadJson(response);
        Assert.Equal(account.Name, json.GetProperty("name").GetString());
        Assert.Equal(account.TaxRateId, json.GetProperty("taxRate").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    // ---- PUT (rename) ----

    [Fact]
    public async Task Update_Renames_Returns200WithNewETag_AndWritesOneChangedEntryForTheName()
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        var name = UniqueName();

        var response = await Rename(client, account.Id, $"{{\"name\":\"  {name}  \"}}", account.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.Equal(account.Number, json.GetProperty("accountNumber").GetInt32());
        Assert.NotEqual(account.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(response.Headers.ETag.Tag, json.GetProperty("etag").GetString());
        var entries = (await History(client, account.Id)).EnumerateArray().ToArray();
        Assert.Equal(["Changed", "Created"], entries.Select(e => e.GetProperty("event").GetString()!));
        var change = Assert.Single(entries[0].GetProperty("changes").EnumerateArray().ToArray());
        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal(account.Name, change.GetProperty("old").GetString());
        Assert.Equal(name, change.GetProperty("new").GetString());
    }

    [Fact]
    public async Task Update_WithTheSameName_IsANoOp_SameETag_NoEntry()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await Rename(client, account.Id, $"{{\"name\":\"{account.Name}\"}}", account.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(account.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task Update_ChangingOnlyTheCapitalisationOfTheOwnName_IsAllowed()
    {
        using var client = Admin();
        var account = await CreateAccount(client, name: $"erlöse {Guid.NewGuid():N}");
        var upper = account.Name.ToUpperInvariant();

        var response = await Rename(client, account.Id, $"{{\"name\":\"{upper}\"}}", account.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(upper, (await ReadJson(response)).GetProperty("name").GetString());
        Assert.Equal(2, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task Update_NameOfAnotherAccount_Returns409Duplicate_AndChangesNothing()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        var first = await CreateAccount(client, rate.Id);
        var second = await CreateAccount(client, rate.Id);

        var response = await Rename(client, second.Id, $"{{\"name\":\"{first.Name.ToUpperInvariant()}\"}}", second.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        Assert.Equal(1, await HistoryCount(second.Id));
    }

    [Theory]
    [InlineData("accountNumber")]
    [InlineData("taxRateId")]
    public async Task Update_WithAFixedProperty_Returns400NotChangeable_EvenWithTheCurrentValue(string field)
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        var value = field == "accountNumber" ? account.Number.ToString() : $"\"{account.TaxRateId}\"";

        var response = await Rename(client, account.Id, $"{{\"name\":\"{UniqueName()}\",\"{field}\":{value}}}", account.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notChangeable"], Errors(await ReadJson(response), field));
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    [Theory]
    [InlineData("{}", "required")]
    [InlineData("{\"name\":\"\"}", "required")]
    public async Task Update_WithoutAName_Returns400Required(string body, string code)
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await Rename(client, account.Id, body, account.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Update_OfADeactivatedAccount_IsAllowed()
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        var off = await SetActive(client, $"{Url}/{account.Id}", false, account.ETag);
        var name = UniqueName();

        var response = await Rename(client, account.Id, $"{{\"name\":\"{name}\"}}", off.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.False(json.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Update_ChecksExistenceThenIfMatchPresenceThenValue_AndRefusalsChangeNothing()
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        var body = $"{{\"name\":\"{UniqueName()}\"}}";

        Assert.Equal(HttpStatusCode.NotFound, (await Rename(client, Guid.NewGuid(), body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Rename(client, account.Id, body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Rename(client, account.Id, body, "*")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Rename(client, account.Id, body, "\"0000000000000000\"")).StatusCode);

        var current = await ReadJson(await client.GetAsync($"{Url}/{account.Id}"));
        Assert.Equal(account.Name, current.GetProperty("name").GetString());
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    // ---- PUT active ----

    [Fact]
    public async Task SetActive_Deactivate_ThenReactivate_ReturnNewETags_AndOneEntryEach()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var off = await SetActive(client, $"{Url}/{account.Id}", false, account.ETag);

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.False((await ReadJson(off)).GetProperty("isActive").GetBoolean());
        Assert.NotEqual(account.ETag, off.Headers.ETag!.Tag);

        var on = await SetActive(client, $"{Url}/{account.Id}", true, off.Headers.ETag.Tag);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await ReadJson(on)).GetProperty("isActive").GetBoolean());
        Assert.NotEqual(off.Headers.ETag.Tag, on.Headers.ETag!.Tag);
        var history = await History(client, account.Id);
        Assert.Equal(["Reactivated", "Deactivated", "Created"], Events(history));
        foreach (var entry in history.EnumerateArray().Take(2))
        {
            var change = Assert.Single(entry.GetProperty("changes").EnumerateArray().ToArray());
            Assert.Equal("isActive", change.GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task SetActive_ToTheCurrentStatus_IsANoOp_SameETag_NoEntry()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await SetActive(client, $"{Url}/{account.Id}", true, account.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(account.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task SetActive_ReactivationWithADeactivatedTaxRate_Returns409ReactivationBlocked_AndChangesNothing()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        var account = await CreateAccount(client, rate.Id);
        var off = await SetActive(client, $"{Url}/{account.Id}", false, account.ETag);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, $"{RatesUrl}/{rate.Id}", false, rate.ETag)).StatusCode);

        var response = await SetActive(client, $"{Url}/{account.Id}", true, off.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("reactivationBlocked", problem.GetProperty("code").GetString());
        var blockedBy = problem.GetProperty("blockedBy");
        Assert.Equal("taxRate", blockedBy.GetProperty("type").GetString());
        Assert.Equal(rate.Id, blockedBy.GetProperty("id").GetGuid());
        Assert.Equal(rate.Percentage, blockedBy.GetProperty("percentage").GetDecimal());
        var current = await ReadJson(await client.GetAsync($"{Url}/{account.Id}"));
        Assert.False(current.GetProperty("isActive").GetBoolean());
        Assert.Equal(["Deactivated", "Created"], Events(await History(client, account.Id)));
    }

    [Fact]
    public async Task SetActive_DeactivatingAnAccountWhoseTaxRateIsInactive_IsAllowed()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        var account = await CreateAccount(client, rate.Id);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, $"{RatesUrl}/{rate.Id}", false, rate.ETag)).StatusCode);

        var response = await SetActive(client, $"{Url}/{account.Id}", false, account.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"isActive\":null}")]
    [InlineData("{\"isActive\":\"true\"}")]
    public async Task SetActive_WithoutABoolean_Returns400Required(string body)
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{account.Id}/active", account.ETag, Json(body)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "isActive"));
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task SetActive_ChecksExistenceThenIfMatchPresenceThenValue()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(client, $"{Url}/{Guid.NewGuid()}", false, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await SetActive(client, $"{Url}/{account.Id}", false, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await SetActive(client, $"{Url}/{account.Id}", false, "\"0000000000000000\"")).StatusCode);
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    // ---- DELETE ----

    [Fact]
    public async Task Delete_Returns204_WritesOneDeletedEntryThatOutlivesTheAccount_AndNumberAndNameAreReusable()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var response = await Delete(client, account.Id, account.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await AccountCount(account.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{account.Id}")).StatusCode);
        var entries = (await History(client, account.Id)).EnumerateArray().ToArray();
        Assert.Equal(["Deleted", "Created"], entries.Select(e => e.GetProperty("event").GetString()!));
        var changes = entries[0].GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["accountNumber", "name", "taxRate", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal(account.Number, changes[0].GetProperty("old").GetInt32());
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));

        var again = await Post(client, new { accountNumber = account.Number, name = account.Name, taxRateId = account.TaxRateId });

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task Delete_OfAUsedAccount_Returns409InUseWithCount_AndChangesNothing()
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        await InsertCategory(account.Id);
        await InsertCategory(account.Id);

        var response = await Delete(client, account.Id, account.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await AccountCount(account.Id));
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task Delete_ChecksExistenceThenIfMatchPresenceThenValue()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, Guid.NewGuid(), null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Delete(client, account.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Delete(client, account.Id, "\"0000000000000000\"")).StatusCode);
        Assert.Equal(1, await AccountCount(account.Id));
        Assert.Equal(1, await HistoryCount(account.Id));
    }

    [Fact]
    public async Task Delete_WithAStaleETag_AfterAChange_Returns412()
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, $"{Url}/{account.Id}", false, account.ETag)).StatusCode);

        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Delete(client, account.Id, account.ETag)).StatusCode);
        Assert.Equal(1, await AccountCount(account.Id));
    }

    [Fact]
    public async Task TheTaxRate_CountsTheAccount_AndCannotBeDeletedWhileItIsUsed()
    {
        using var client = Admin();
        var account = await CreateAccount(client);

        var rate = await ReadJson(await client.GetAsync($"{RatesUrl}/{account.TaxRateId}"));
        Assert.Equal(1, rate.GetProperty("proceedsAccountCount").GetInt32());
        var response = await client.SendAsync(Request(HttpMethod.Delete, $"{RatesUrl}/{account.TaxRateId}", rate.GetProperty("etag").GetString()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("inUse", (await ReadJson(response)).GetProperty("code").GetString());
    }

    // ---- history ----

    [Fact]
    public async Task History_OfAnUnknownId_Is404()
    {
        using var client = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}/history")).StatusCode);
    }

    [Fact]
    public async Task History_HasOneEntryPerAction_AndNoneForRefusals()
    {
        using var client = Admin();
        var account = await CreateAccount(client);
        var renamed = await Rename(client, account.Id, $"{{\"name\":\"{UniqueName()}\"}}", account.ETag);
        var etag = renamed.Headers.ETag!.Tag;

        // Refusals: duplicate number on create, notChangeable, stale ETag, blocked delete.
        await Post(client, new { accountNumber = account.Number, name = UniqueName(), taxRateId = account.TaxRateId });
        await Rename(client, account.Id, $"{{\"name\":\"x\",\"accountNumber\":{account.Number}}}", etag);
        await Rename(client, account.Id, "{\"name\":\"y\"}", account.ETag);
        await InsertCategory(account.Id);
        await Delete(client, account.Id, etag);

        Assert.Equal(["Changed", "Created"], Events(await History(client, account.Id)));
    }
}
