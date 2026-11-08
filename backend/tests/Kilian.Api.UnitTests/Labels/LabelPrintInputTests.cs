using System.Text.Json;
using Kilian.Api.Labels;

namespace Kilian.Api.UnitTests.Labels;

public sealed class LabelPrintInputTests
{
    private const string JobId = "6f1c2a8e-7b1d-4c55-9a52-0e3b8d2f4a10";
    private const string ArticleA = "11111111-1111-4111-8111-111111111111";
    private const string ArticleB = "22222222-2222-4222-8222-222222222222";

    [Fact]
    public void Parse_ValidBody_ReturnsItemsInRequestOrder()
    {
        var result = Parse(Body(JobId, Item(ArticleA, "3"), Item(ArticleB, "1")));

        Assert.Null(result.Error);
        Assert.NotNull(result.Value);
        Assert.Equal(Guid.Parse(JobId), result.Value.JobId);
        Assert.Equal(2, result.Value.Items.Count);
        Assert.Equal(Guid.Parse(ArticleA), result.Value.Items[0].ArticleId);
        Assert.Equal(3, result.Value.Items[0].Count);
        Assert.Equal(Guid.Parse(ArticleB), result.Value.Items[1].ArticleId);
        Assert.Equal(1, result.Value.Items[1].Count);
    }

    [Fact]
    public void Parse_JobIdMissing_IsRequired()
    {
        AssertError(Parse($"{{\"items\":[{Item(ArticleA, "1")}]}}"), "jobId", "required");
    }

    [Fact]
    public void Parse_JobIdNull_IsRequired()
    {
        AssertError(Parse($"{{\"jobId\":null,\"items\":[{Item(ArticleA, "1")}]}}"), "jobId", "required");
    }

    [Fact]
    public void Parse_JobIdNotAGuid_IsInvalidFormat()
    {
        AssertError(Parse(Body("not-a-guid", Item(ArticleA, "1"))), "jobId", "invalidFormat");
    }

    [Fact]
    public void Parse_ItemsMissing_IsRequired()
    {
        AssertError(Parse($"{{\"jobId\":\"{JobId}\"}}"), "items", "required");
    }

    [Fact]
    public void Parse_ItemsEmpty_IsRequired()
    {
        AssertError(Parse(Body(JobId)), "items", "required");
    }

    [Fact]
    public void Parse_MoreThanFiveHundredItems_IsTooMany()
    {
        var items = string.Join(",", Enumerable.Range(0, 501).Select(_ => Item(Guid.NewGuid().ToString(), "1")));

        AssertError(Parse(Body(JobId, items)), "items", "tooMany");
    }

    [Fact]
    public void Parse_FiveHundredItems_IsAccepted()
    {
        var items = string.Join(",", Enumerable.Range(0, 500).Select(_ => Item(Guid.NewGuid().ToString(), "1")));

        var result = Parse(Body(JobId, items));

        Assert.Null(result.Error);
        Assert.Equal(500, result.Value!.Items.Count);
    }

    [Fact]
    public void Parse_ArticleIdMissing_IsRequired()
    {
        AssertError(Parse(Body(JobId, "{\"count\":1}")), "items[0].articleId", "required");
    }

    [Fact]
    public void Parse_ArticleIdNotAGuid_IsInvalidFormat()
    {
        AssertError(Parse(Body(JobId, Item("abc", "1"))), "items[0].articleId", "invalidFormat");
    }

    [Fact]
    public void Parse_SameArticleTwice_IsDuplicateInList()
    {
        AssertError(Parse(Body(JobId, Item(ArticleA, "1"), Item(ArticleB, "2"), Item(ArticleA, "3"))), "items[2].articleId", "duplicateInList");
    }

    [Fact]
    public void Parse_CountMissing_IsRequired()
    {
        AssertError(Parse(Body(JobId, "{\"articleId\":\"" + ArticleA + "\"}")), "items[0].count", "required");
    }

    [Theory]
    [InlineData("2.5")]
    [InlineData("\"3\"")]
    public void Parse_CountNotAWholeNumber_IsNotWholeNumber(string count)
    {
        AssertError(Parse(Body(JobId, Item(ArticleA, count))), "items[0].count", "notWholeNumber");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("51")]
    [InlineData("-1")]
    public void Parse_CountOutsideOneToFifty_IsOutOfRange(string count)
    {
        AssertError(Parse(Body(JobId, Item(ArticleA, count))), "items[0].count", "outOfRange");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("50")]
    public void Parse_CountOneOrFifty_IsAccepted(string count)
    {
        var result = Parse(Body(JobId, Item(ArticleA, count)));

        Assert.Null(result.Error);
        Assert.Equal(int.Parse(count), result.Value!.Items[0].Count);
    }

    private static LabelPrintInputResult Parse(string json) =>
        LabelPrintInput.Parse(JsonDocument.Parse(json).RootElement.Clone());

    private static void AssertError(LabelPrintInputResult result, string field, string code)
    {
        Assert.Null(result.Value);
        Assert.NotNull(result.Error);
        Assert.Equal(field, result.Error.Field);
        Assert.Equal(code, result.Error.Code);
    }

    private static string Body(string jobId, params string[] items) =>
        $"{{\"jobId\":\"{jobId}\",\"items\":[{string.Join(",", items)}]}}";

    private static string Item(string articleId, string count) =>
        $"{{\"articleId\":\"{articleId}\",\"count\":{count}}}";
}
