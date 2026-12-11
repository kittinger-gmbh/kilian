using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Labels;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Printing the card number of a customer as a price-free label (feature 015, US6; FR-047, FR-048, contracts/openapi.yaml
/// <c>printCustomerCardLabels</c>). The fake label connector plays the printer, so a print returns its outcome and the labels it decoded.
/// Written before the endpoint (T109).
/// </summary>
public sealed class CustomerCardLabelTests : IClassFixture<FakeConnectorFixture>
{
    private readonly KilianFactory _factory;
    private readonly LabelApi _labels;

    public CustomerCardLabelTests(FakeConnectorFixture fixture)
    {
        _factory = fixture.Factory;
        _labels = new LabelApi(_factory);
        _ = _factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private HttpClient User() => _factory.CreateClientAs(Caller.User);

    private static string LabelsUrl(Guid id) => $"/api/customers/{id}/card-labels";

    internal static JsonObject Body(Guid jobId, Guid printerId, int count) => new()
    {
        ["jobId"] = jobId.ToString(),
        ["printerId"] = printerId.ToString(),
        ["count"] = count,
    };

    private static Task<HttpResponseMessage> Print(HttpClient client, Guid customerId, JsonObject body) =>
        client.PostAsync(LabelsUrl(customerId), Json(body.ToJsonString()));

    /// <summary>The labels the fake connector decoded for a job, as (EAN, price) in print order; the price is null for card labels.</summary>
    private async Task<List<(string? Ean, decimal? Price)>> RecordedLabels(Guid jobId)
    {
        using var response = await _factory.CreateClient().GetAsync("/api/test/label-jobs");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJson(response);
        var labels = new List<(string?, decimal?)>();
        foreach (var job in body.GetProperty("jobs").EnumerateArray())
        {
            if (job.GetProperty("jobId").GetString() != jobId.ToString())
            {
                continue;
            }

            foreach (var label in job.GetProperty("labels").EnumerateArray())
            {
                var price = label.GetProperty("price");
                labels.Add((label.GetProperty("ean").GetString(), price.ValueKind == JsonValueKind.Null ? null : price.GetDecimal()));
            }
        }

        return labels;
    }

    [Fact]
    public async Task Print_RecordsTheCardEanWithCustomerIdAndNoPrice()
    {
        var (customerId, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var jobId = Guid.NewGuid();

        using var response = await Print(Admin(), customerId, Body(jobId, LabelApi.DefaultPrinterId, 1));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await ReadJson(response);
        Assert.Equal("sent", result.GetProperty("outcome").GetString());
        Assert.Equal(1, result.GetProperty("labelCount").GetInt32());

        var job = await _labels.Job(jobId);
        Assert.NotNull(job);
        using var items = JsonDocument.Parse(job!.Items);
        var item = items.RootElement[0];
        Assert.Equal(card, item.GetProperty("ean").GetString());
        Assert.Equal(customerId, item.GetProperty("customerId").GetGuid());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("price").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("articleId").ValueKind);

        Assert.Equal(new (string?, decimal?)[] { (card, null) }, await RecordedLabels(jobId));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(0, false)]
    [InlineData(51, false)]
    public async Task Count_IsBetweenOneAndFifty(int count, bool accepted)
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var jobId = Guid.NewGuid();

        using var response = await Print(Admin(), customerId, Body(jobId, LabelApi.DefaultPrinterId, count));

        if (accepted)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(count, (await RecordedLabels(jobId)).Count);
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(new[] { "outOfRange" }, Errors(await ReadJson(response), "count"));
            Assert.Null(await _labels.Job(jobId));
        }
    }

    [Fact]
    public async Task SameJobId_PrintsOnce()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var jobId = Guid.NewGuid();
        var body = Body(jobId, LabelApi.DefaultPrinterId, 2);

        using var first = await Print(Admin(), customerId, body);
        using var second = await Print(Admin(), customerId, body);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, await _labels.JobRowCount(jobId));
        Assert.Equal(2, (await RecordedLabels(jobId)).Count);
    }

    [Fact]
    public async Task ReusedJobIdWithAnotherCount_Returns409JobIdReused()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var jobId = Guid.NewGuid();
        using (await Print(Admin(), customerId, Body(jobId, LabelApi.DefaultPrinterId, 1)))
        {
        }

        using var response = await Print(Admin(), customerId, Body(jobId, LabelApi.DefaultPrinterId, 2));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("jobIdReused", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(CustomerStatus.Deactivated, "customerInactive")]
    [InlineData(CustomerStatus.Anonymised, "customerAnonymised")]
    public async Task InactiveOrAnonymisedCustomer_IsRefusedWithoutAJob(CustomerStatus status, string code)
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster", status: status);
        var jobId = Guid.NewGuid();

        using var response = await Print(Admin(), customerId, Body(jobId, LabelApi.DefaultPrinterId, 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(0, await _labels.JobRowCount(jobId));
    }

    [Fact]
    public async Task UnknownCustomer_Returns404()
    {
        using var response = await Print(Admin(), Guid.NewGuid(), Body(Guid.NewGuid(), LabelApi.DefaultPrinterId, 1));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UnknownPrinter_Returns404PrinterNotFound()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");

        using var response = await Print(Admin(), customerId, Body(Guid.NewGuid(), Guid.NewGuid(), 1));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("printerNotFound", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task DisconnectedPrinter_Returns409PrinterUnavailable()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var jobId = Guid.NewGuid();
        var printers = new PrinterApi(_factory);
        printers.SetConnected(LabelApi.DefaultPrinterId, false);
        try
        {
            using var response = await Print(Admin(), customerId, Body(jobId, LabelApi.DefaultPrinterId, 1));

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("printerUnavailable", (await ReadJson(response)).GetProperty("code").GetString());
            Assert.Equal(0, await _labels.JobRowCount(jobId));
        }
        finally
        {
            printers.SetConnected(LabelApi.DefaultPrinterId, true);
        }
    }

    [Fact]
    public async Task Anonymous_Returns401AndNoRole_Returns403()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var body = Body(Guid.NewGuid(), LabelApi.DefaultPrinterId, 1).ToJsonString();

        using var anonymous = await _factory.CreateClientAs(Caller.Anonymous).PostAsync(LabelsUrl(customerId), Json(body));
        using var noRole = await _factory.CreateClientAs(Caller.NoRole).PostAsync(LabelsUrl(customerId), Json(body));

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
    }

    [Fact]
    public async Task UserMayPrint()
    {
        var (customerId, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var jobId = Guid.NewGuid();

        using var response = await Print(User(), customerId, Body(jobId, LabelApi.DefaultPrinterId, 1));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

/// <summary>The fake connector host with a log capture, for the privacy test of the card labels.</summary>
public sealed class CardLabelLogFixture : IDisposable
{
    public KilianFactory Factory { get; } = LabelApi.NewFakeConnectorFactory();

    public CapturingLoggerProvider Logs { get; } = new();

    public CardLabelLogFixture() => Factory.LogProvider = Logs;

    public void Dispose() => Factory.Dispose();
}

/// <summary>
/// The logs of a card label print carry the customer id, never the name or the card number (FR-046, FR-047).
/// </summary>
public sealed class CustomerCardLabelLoggingTests : IClassFixture<CardLabelLogFixture>
{
    private readonly CardLabelLogFixture _fixture;

    public CustomerCardLabelLoggingTests(CardLabelLogFixture fixture)
    {
        _fixture = fixture;
        _ = new LabelApi(fixture.Factory);
        _ = fixture.Factory.CreateClient();
    }

    [Fact]
    public async Task PrintLog_HoldsTheCustomerIdAndNoPersonalData()
    {
        var factory = _fixture.Factory;
        var secret = "Geheim" + Guid.NewGuid().ToString("N");
        var (customerId, card) = await SeedWithCard(factory, secret, secret);
        var jobId = Guid.NewGuid();

        using var response = await factory.CreateClientAs(Caller.Admin).PostAsync(
            $"/api/customers/{customerId}/card-labels",
            Json(CustomerCardLabelTests.Body(jobId, LabelApi.DefaultPrinterId, 1).ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var lines = _fixture.Logs.Entries.Where(line => line.Text.Contains(jobId.ToString())).ToList();
        Assert.NotEmpty(lines);
        var text = string.Join(' ', lines.Select(line => line.Text + " " + string.Join(' ', line.Values.Select(v => v.Key + "=" + v.Value))));
        Assert.Contains(customerId.ToString(), text);
        Assert.DoesNotContain(secret, text);
        Assert.DoesNotContain(card, text);
    }
}
