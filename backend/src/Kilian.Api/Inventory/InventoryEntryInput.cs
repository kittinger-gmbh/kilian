using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Inventory;

/// <summary>
/// The body of <c>POST …/entries</c> (the <c>InventoryEntryCreate</c> schema): the client-created entry id, the article, the counted quantity,
/// the valuation per unit and the "Bewertung merken" request. Read by hand (see <see cref="InventoryEntryEndpoints"/>) so that a missing or
/// invalid value is a field error code (data-model "Validation codes").
/// </summary>
public sealed record InventoryEntryCreateInput(Guid Id, Guid ArticleId, decimal Quantity, decimal Valuation, bool RememberValuation, string? ArticleEtag)
{
    /// <summary>Largest quantity the column <c>decimal(8,3)</c> holds.</summary>
    public const decimal MaxQuantity = 99999.999m;

    /// <summary>Largest valuation the column <c>decimal(7,2)</c> holds.</summary>
    public const decimal MaxValuation = 99999.99m;

    /// <summary>Reads and validates the body; <paramref name="errors"/> is empty when it returns <c>true</c>.</summary>
    public static bool TryRead(JsonElement root, out InventoryEntryCreateInput? input, out Dictionary<string, string[]> errors)
    {
        errors = [];

        var idText = JsonBody.GetString(root, "id");
        var id = Guid.Empty;
        if (idText is null)
        {
            errors["id"] = ["required"];
        }
        else if (!Guid.TryParse(idText, out id))
        {
            errors["id"] = ["invalidEntryId"];
        }

        var articleText = JsonBody.GetString(root, "articleId");
        var articleId = Guid.Empty;
        if (articleText is null)
        {
            errors["articleId"] = ["required"];
        }
        else if (!Guid.TryParse(articleText, out articleId))
        {
            errors["articleId"] = ["notFound"];
        }

        var quantity = ReadNumber(root, "quantity", out var quantityError);
        if (quantityError is null && quantity is { } q)
        {
            quantityError = q <= 0 ? "notPositive" : q > MaxQuantity ? "outOfRange" : q * 1000 % 1 != 0 ? "tooManyDecimals" : null;
        }

        if (quantityError is not null)
        {
            errors["quantity"] = [quantityError];
        }

        var valuation = ReadNumber(root, "valuation", out var valuationError);
        if (valuationError is null && valuation is { } v)
        {
            valuationError = v is < 0 or > MaxValuation ? "outOfRange" : v * 100 % 1 != 0 ? "tooManyDecimals" : null;
        }

        if (valuationError is not null)
        {
            errors["valuation"] = [valuationError];
        }

        var remember = JsonBody.GetBoolean(root, "rememberValuation") ?? false;
        var etag = JsonBody.GetString(root, "articleEtag");
        if (remember && string.IsNullOrEmpty(etag))
        {
            errors["articleEtag"] = ["required"];
        }

        input = errors.Count == 0 ? new InventoryEntryCreateInput(id, articleId, quantity!.Value, valuation!.Value, remember, etag) : null;
        return errors.Count == 0;
    }

    /// <summary>The number of a property: <c>required</c> when absent or <c>null</c>, <c>invalidNumber</c> when not a number, <c>outOfRange</c> beyond <see cref="decimal"/>.</summary>
    private static decimal? ReadNumber(JsonElement root, string name, out string? error)
    {
        error = null;
        JsonElement? found = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals(name))
            {
                found = property.Value;
            }
        }

        if (found is not { } value || value.ValueKind == JsonValueKind.Null)
        {
            error = "required";
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number)
        {
            error = "invalidNumber";
            return null;
        }

        if (value.TryGetDecimal(out var number))
        {
            return number;
        }

        error = "outOfRange";
        return null;
    }
}
