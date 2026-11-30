using System.Text.Json;

namespace Kilian.Api.Labels;

/// <summary>One article of a print request: how many labels of it to print.</summary>
public sealed record LabelPrintItem(Guid ArticleId, int Count);

/// <summary>A parsed <c>LabelPrintRequest</c>: the client's <c>jobId</c>, the selected <c>printerId</c> and the items in request order.</summary>
public sealed record LabelPrintRequest(Guid JobId, Guid PrinterId, IReadOnlyList<LabelPrintItem> Items);

/// <summary>The first validation error: the field (<c>jobId</c>, <c>printerId</c>, <c>items</c>, <c>items[i].articleId</c>, <c>items[i].count</c>) and the code (data-model.md).</summary>
public sealed record LabelPrintError(string Field, string Code);

/// <summary>The parsed request, or the first error and no request.</summary>
public sealed record LabelPrintInputResult(LabelPrintRequest? Value, LabelPrintError? Error);

/// <summary>
/// Parses and validates the body of <c>POST /api/label-prints</c> from a <see cref="JsonElement"/>, like <c>Stock.Quantity</c>
/// (data-model.md, Validation codes). Returns the first error in request order: <c>jobId</c>, then <c>printerId</c>, then <c>items</c>,
/// then each item's <c>articleId</c> and <c>count</c>.
/// </summary>
public static class LabelPrintInput
{
    public const int MaxItems = 500;
    public const int MinCount = 1;
    public const int MaxCount = 50;

    public static LabelPrintInputResult Parse(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return Fail("jobId", "required");
        }

        if (!Present(body, "jobId", out var jobIdElement))
        {
            return Fail("jobId", "required");
        }

        if (jobIdElement.ValueKind != JsonValueKind.String || !Guid.TryParse(jobIdElement.GetString(), out var jobId))
        {
            return Fail("jobId", "invalidFormat");
        }

        if (!Present(body, "printerId", out var printerIdElement))
        {
            return Fail("printerId", "required");
        }

        if (printerIdElement.ValueKind != JsonValueKind.String || !Guid.TryParse(printerIdElement.GetString(), out var printerId))
        {
            return Fail("printerId", "invalidFormat");
        }

        if (!Present(body, "items", out var itemsElement) || itemsElement.ValueKind != JsonValueKind.Array || itemsElement.GetArrayLength() == 0)
        {
            return Fail("items", "required");
        }

        if (itemsElement.GetArrayLength() > MaxItems)
        {
            return Fail("items", "tooMany");
        }

        var items = new List<LabelPrintItem>(itemsElement.GetArrayLength());
        var seen = new HashSet<Guid>();
        var index = 0;
        foreach (var item in itemsElement.EnumerateArray())
        {
            var prefix = $"items[{index}]";
            var articleField = prefix + ".articleId";
            var countField = prefix + ".count";

            if (item.ValueKind != JsonValueKind.Object || !Present(item, "articleId", out var articleElement))
            {
                return Fail(articleField, "required");
            }

            if (articleElement.ValueKind != JsonValueKind.String || !Guid.TryParse(articleElement.GetString(), out var articleId))
            {
                return Fail(articleField, "invalidFormat");
            }

            if (!seen.Add(articleId))
            {
                return Fail(articleField, "duplicateInList");
            }

            if (!Present(item, "count", out var countElement))
            {
                return Fail(countField, "required");
            }

            if (countElement.ValueKind != JsonValueKind.Number)
            {
                return Fail(countField, "notWholeNumber");
            }

            if (!countElement.TryGetDecimal(out var count) || count != decimal.Truncate(count))
            {
                return countElement.TryGetDecimal(out _) ? Fail(countField, "notWholeNumber") : Fail(countField, "outOfRange");
            }

            if (count < MinCount || count > MaxCount)
            {
                return Fail(countField, "outOfRange");
            }

            items.Add(new LabelPrintItem(articleId, (int)count));
            index++;
        }

        return new LabelPrintInputResult(new LabelPrintRequest(jobId, printerId, items), null);
    }

    private static bool Present(JsonElement element, string name, out JsonElement value) =>
        element.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;

    private static LabelPrintInputResult Fail(string field, string code) => new(null, new LabelPrintError(field, code));
}
