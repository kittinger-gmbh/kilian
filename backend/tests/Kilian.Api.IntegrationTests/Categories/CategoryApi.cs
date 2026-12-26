using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>Shared helpers of the category tests: seeding rates, accounts and categories through the API, raw SQL and parallel calls.</summary>
internal sealed class CategoryApi(KilianFactory factory)
{
    public const string Url = "/api/categories";
    public const string AccountsUrl = "/api/proceeds-accounts";
    public const byte CategoryType = 3; // HistoryEntityType.Category

    private static int _number = 4000;
    private static int _rate = 7000;
    private static int _name;

    public sealed record Account(Guid Id, string ETag);

    public sealed record Cat(Guid Id, string Name, string ETag);

    public KilianFactory Factory => factory;

    public HttpClient Admin() => factory.CreateClientAs(Caller.Admin);

    public static string UniqueName(string prefix = "Kategorie") => $"{prefix} {Interlocked.Increment(ref _name)} {Guid.NewGuid():N}";

    public static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    public static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    public static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    public static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch = null, string? json = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = json is null ? null : Json(json) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    public static async Task<HttpResponseMessage[]> Parallel(params Func<Task<HttpResponseMessage>>[] calls)
    {
        var gate = new TaskCompletionSource();
        async Task<HttpResponseMessage> Run(Func<Task<HttpResponseMessage>> call)
        {
            await gate.Task;
            return await call();
        }

        var tasks = calls.Select(Run).ToArray();
        gate.SetResult();
        return await Task.WhenAll(tasks);
    }

    public async Task<Account> CreateAccount(HttpClient client, bool active = true)
    {
        // The category is optional until a register is in operation (feature 012); a test class that seeds one needs it.
        var percentage = 1m + Interlocked.Increment(ref _rate) % 8000 / 100m;
        var rate = await client.PostAsJsonAsync("/api/tax-rates", new { percentage, rksvCategory = "special" });
        Assert.Equal(HttpStatusCode.Created, rate.StatusCode);
        var rateId = (await ReadJson(rate)).GetProperty("id").GetGuid();
        var number = (short)(4000 + Interlocked.Increment(ref _number) % 1000);
        var response = await client.PostAsJsonAsync(AccountsUrl, new { accountNumber = number, name = UniqueName("Konto"), taxRateId = rateId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var account = new Account((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
        return active ? account : await DeactivateAccount(client, account);
    }

    public static async Task<Account> DeactivateAccount(HttpClient client, Account account)
    {
        var off = await client.SendAsync(Request(HttpMethod.Put, $"{AccountsUrl}/{account.Id}/active", account.ETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        return account with { ETag = off.Headers.ETag!.Tag };
    }

    public static Task<HttpResponseMessage> Post(HttpClient client, string name, Guid accountId, Guid? parentId = null) =>
        client.PostAsJsonAsync(Url, parentId is null ? new { name, proceedsAccountId = accountId, parentId = (Guid?)null } : new { name, proceedsAccountId = accountId, parentId });

    public async Task<Cat> CreateCategory(HttpClient client, Guid accountId, Guid? parentId = null, string? name = null)
    {
        name ??= UniqueName();
        var response = await Post(client, name, accountId, parentId);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new Cat((await ReadJson(response)).GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    public static Task<HttpResponseMessage> Put(HttpClient client, Guid id, string name, Guid accountId, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, JsonSerializer.Serialize(new { name, proceedsAccountId = accountId })));

    public static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", ifMatch));

    /// <summary>The ETag of a category as the list shows it.</summary>
    public static async Task<string> ListETag(HttpClient client, Guid id) => (await ListItem(client, id)).GetProperty("etag").GetString()!;

    public static async Task<JsonElement> ListItem(HttpClient client, Guid id)
    {
        var list = await ReadJson(await client.GetAsync(Url));
        return list.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id);
    }

    public async Task<T> Scalar<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    public Task Execute(string sql, params (string Name, object Value)[] parameters) => Scalar<object?>(sql + "; SELECT 0", parameters);

    public Task<int> HistoryCount(Guid id) =>
        Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {CategoryType} AND EntityId = @id", ("@id", id));

    public Task<int> CategoryCount(Guid id) => Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Id = @id", ("@id", id));

    public async Task<JsonElement> History(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    public static string[] Events(JsonElement history) =>
        history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray();
}
