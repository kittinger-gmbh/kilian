using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Articles;

/// <summary>
/// Request body for creating an article. Validation returns error codes, not prose. EAN entries are validated by the EAN story
/// (US2); here <see cref="Eans"/> is only read.
/// </summary>
public sealed record ArticleInput(
    string? Name,
    Guid? VendorId,
    Guid? CategoryId,
    decimal? BuyingPrice,
    decimal? SellingPrice,
    IReadOnlyList<string> Eans,
    bool GenerateCustomEan)
{
    /// <summary>Largest price the column <c>decimal(7,2)</c> holds.</summary>
    public const decimal MaxPrice = 99999.99m;

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>
    /// Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent (a price beyond the range of
    /// <see cref="decimal"/> counts as out of range). Missing <c>eans</c> means no EANs; <c>generateCustomEan</c> defaults to false.
    /// </summary>
    public static ArticleInput From(JsonElement root) =>
        new(
            JsonBody.GetString(root, "name"),
            Guid.TryParse(JsonBody.GetString(root, "vendorId"), out var vendorId) ? vendorId : null,
            Guid.TryParse(JsonBody.GetString(root, "categoryId"), out var categoryId) ? categoryId : null,
            JsonBody.GetDecimal(root, "buyingPrice"),
            JsonBody.GetDecimal(root, "sellingPrice"),
            ReadEans(root),
            JsonBody.GetBoolean(root, "generateCustomEan") ?? false);

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (VendorId is null)
        {
            errors["vendorId"] = ["required"];
        }

        if (CategoryId is null)
        {
            errors["categoryId"] = ["required"];
        }

        if (ValidatePrice(BuyingPrice) is { } buyingError)
        {
            errors["buyingPrice"] = [buyingError];
        }

        if (ValidatePrice(SellingPrice) is { } sellingError)
        {
            errors["sellingPrice"] = [sellingError];
        }

        return errors;
    }

    private static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        if (name.Length > Article.NameMaxLength)
        {
            return "tooLong";
        }

        return name.Any(char.IsControl) ? "invalidCharacters" : null;
    }

    /// <summary>Greater than 0 and at most <see cref="MaxPrice"/>, at most two decimal places. The range is checked first, so a value beyond the column is never written.</summary>
    private static string? ValidatePrice(decimal? price)
    {
        if (price is not { } value)
        {
            return "required";
        }

        if (value is <= 0 or > MaxPrice)
        {
            return "outOfRange";
        }

        return value * 100 % 1 != 0 ? "tooManyDecimals" : null;
    }

    /// <summary>The string entries of <c>eans</c>; anything else in the array is ignored here and validated by the EAN story.</summary>
    private static IReadOnlyList<string> ReadEans(JsonElement root)
    {
        var eans = new List<string>();
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals("eans") && property.Value.ValueKind == JsonValueKind.Array)
            {
                eans.AddRange(property.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
            }
        }

        return eans;
    }
}
