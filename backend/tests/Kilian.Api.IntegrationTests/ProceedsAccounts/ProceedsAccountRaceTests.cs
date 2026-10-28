using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.ProceedsAccounts;

/// <summary>
/// Two parallel requests that must not break a rule between rows (research R5): the update lock on the tax rate and the
/// unique indexes decide, the loser gets 409, never 500. Each scenario runs 20 times.
/// </summary>
public sealed class ProceedsAccountRaceTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/proceeds-accounts";
    private const string RatesUrl = "/api/tax-rates";
    private const int Repetitions = 20;

    private static int _rate = 5000;

    private readonly KilianFactory _factory;

    public ProceedsAccountRaceTests(KilianFactory factory) => _factory = factory;

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string ifMatch, string? json = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = json is null ? null : Json(json) };
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return request;
    }

    private static async Task<HttpResponseMessage[]> Parallel(params Func<Task<HttpResponseMessage>>[] calls)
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

    private async Task<(Guid Id, string ETag)> CreateRate(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(RatesUrl, new { percentage = 1m + Interlocked.Increment(ref _rate) % 8000 / 100m });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> CreateAccount(HttpClient client, Guid rateId, short number, string name) =>
        client.PostAsJsonAsync(Url, new { accountNumber = number, name, taxRateId = rateId });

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

    [Fact]
    public async Task CreateAccount_ParallelWithDeletingItsTaxRate_Yields201Then409InUse_Or204Then409NotFound_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var (rateId, etag) = await CreateRate(client);
            var number = (short)(4100 + i);

            var responses = await Parallel(
                () => CreateAccount(client, rateId, number, $"Konto {Guid.NewGuid():N}"),
                () => client.SendAsync(Request(HttpMethod.Delete, $"{RatesUrl}/{rateId}", etag)));

            var (create, delete) = (responses[0], responses[1]);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
                Assert.Equal("inUse", (await ReadJson(delete)).GetProperty("code").GetString());
                Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM TaxRates WHERE Id = @id", ("@id", rateId)));
                Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ProceedsAccounts WHERE TaxRateId = @id", ("@id", rateId)));
            }
            else
            {
                Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal("notFound", (await ReadJson(create)).GetProperty("errors").GetProperty("taxRateId")[0].GetString());
                Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ProceedsAccounts WHERE AccountNumber = @n", ("@n", number)));
            }
        }
    }

    [Fact]
    public async Task CreateAccount_ParallelWithDeactivatingItsTaxRate_NeverCreatesAnAccountWithAnInactiveRate_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var (rateId, etag) = await CreateRate(client);
            var number = (short)(4200 + i);

            var responses = await Parallel(
                () => CreateAccount(client, rateId, number, $"Konto {Guid.NewGuid():N}"),
                () => client.SendAsync(Request(HttpMethod.Put, $"{RatesUrl}/{rateId}/active", etag, "{\"isActive\":false}")));

            var (create, deactivate) = (responses[0], responses[1]);
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            var stored = await Scalar<int>("SELECT COUNT(*) FROM ProceedsAccounts WHERE AccountNumber = @n", ("@n", number));
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // The account was committed while the rate was still active; the deactivation followed.
                Assert.Equal(1, stored);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal("inactive", (await ReadJson(create)).GetProperty("errors").GetProperty("taxRateId")[0].GetString());
                Assert.Equal(0, stored);
            }

            // Whatever the order, no account is stored against an inactive rate unless it was created before the deactivation.
            Assert.Equal(
                stored,
                await Scalar<int>("SELECT COUNT(*) FROM ProceedsAccounts a JOIN TaxRates r ON r.Id = a.TaxRateId WHERE a.AccountNumber = @n AND r.IsActive = 0", ("@n", number)));
        }
    }

    [Fact]
    public async Task ReactivateAccount_ParallelWithDeactivatingItsTaxRate_NeverLeavesAnAccountActiveThatWasRefused_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var (rateId, rateETag) = await CreateRate(client);
            var number = (short)(4300 + i);
            var created = await CreateAccount(client, rateId, number, $"Konto {Guid.NewGuid():N}");
            var accountId = (await ReadJson(created)).GetProperty("id").GetGuid();
            var off = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{accountId}/active", created.Headers.ETag!.Tag, "{\"isActive\":false}"));
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);

            var responses = await Parallel(
                () => client.SendAsync(Request(HttpMethod.Put, $"{Url}/{accountId}/active", off.Headers.ETag!.Tag, "{\"isActive\":true}")),
                () => client.SendAsync(Request(HttpMethod.Put, $"{RatesUrl}/{rateId}/active", rateETag, "{\"isActive\":false}")));

            var (reactivate, deactivateRate) = (responses[0], responses[1]);
            Assert.Equal(HttpStatusCode.OK, deactivateRate.StatusCode);
            var isActive = await Scalar<bool>("SELECT IsActive FROM ProceedsAccounts WHERE Id = @id", ("@id", accountId));
            if (reactivate.StatusCode == HttpStatusCode.OK)
            {
                // The reactivation committed first, so the account is active and the rate was deactivated afterwards.
                Assert.True(isActive);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, reactivate.StatusCode);
                Assert.Equal("reactivationBlocked", (await ReadJson(reactivate)).GetProperty("code").GetString());
                Assert.False(isActive);
            }
        }
    }

    [Fact]
    public async Task ParallelCreatesWithTheSameNumber_YieldOne201AndOne409_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var (rateId, _) = await CreateRate(client);

        for (var i = 0; i < Repetitions; i++)
        {
            var number = (short)(4400 + i);

            var responses = await Parallel(
                () => CreateAccount(client, rateId, number, $"Konto {Guid.NewGuid():N}"),
                () => CreateAccount(client, rateId, number, $"Konto {Guid.NewGuid():N}"));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order().ToArray());
            var loser = await ReadJson(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal("duplicate", loser.GetProperty("errors").GetProperty("accountNumber")[0].GetString());
        }
    }

    [Fact]
    public async Task ParallelCreatesWithTheSameName_YieldOne201AndOne409_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var (rateId, _) = await CreateRate(client);

        for (var i = 0; i < Repetitions; i++)
        {
            var name = $"Erlöse {Guid.NewGuid():N}";

            var responses = await Parallel(
                () => CreateAccount(client, rateId, (short)(4500 + 2 * i), name),
                () => CreateAccount(client, rateId, (short)(4501 + 2 * i), name.ToUpperInvariant()));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order().ToArray());
            var loser = await ReadJson(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal("duplicate", loser.GetProperty("errors").GetProperty("name")[0].GetString());
        }
    }
}
