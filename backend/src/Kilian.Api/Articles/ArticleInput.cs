using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Customers;
using Kilian.Api.Hosting;

namespace Kilian.Api.Articles;

/// <summary>
/// Request body for creating an article. Validation returns error codes, not prose. The EAN list is normalised and checked entry by entry
/// (<c>eans[i]</c>) and as a whole (<c>eans</c>). <c>mainEan</c> is optional: the EAN that becomes the article's main EAN; it must be in
/// the list (<c>mainEan: notInList</c> otherwise). Both prices are optional here: whether they are required depends on the category, so
/// <see cref="ArticleService"/> decides that (feature 017).
/// </summary>
public sealed record ArticleInput(
    string? Name,
    string? ManufacturerNumber,
    Guid? VendorId,
    Guid? CategoryId,
    decimal? BuyingPrice,
    decimal? SellingPrice,
    decimal? Valuation,
    IReadOnlyList<string> Eans,
    bool GenerateCustomEan,
    string? MainEan = null)
{
    /// <summary>Most EANs one article can carry.</summary>
    public const int MaxEans = 20;

    /// <summary>Largest price the column <c>decimal(7,2)</c> holds.</summary>
    public const decimal MaxPrice = 99999.99m;

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>The trimmed manufacturer number; <c>null</c> when absent or empty.</summary>
    [JsonIgnore]
    public string? TrimmedManufacturerNumber => ManufacturerNumber?.Trim() is { Length: > 0 } number ? number : null;

    /// <summary>
    /// Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent (a price beyond the range of
    /// <see cref="decimal"/> counts as out of range). Missing <c>eans</c> means no EANs; <c>generateCustomEan</c> defaults to false.
    /// </summary>
    public static ArticleInput From(JsonElement root) =>
        new(
            JsonBody.GetString(root, "name"),
            JsonBody.GetString(root, "manufacturerNumber"),
            Guid.TryParse(JsonBody.GetString(root, "vendorId"), out var vendorId) ? vendorId : null,
            Guid.TryParse(JsonBody.GetString(root, "categoryId"), out var categoryId) ? categoryId : null,
            JsonBody.GetDecimal(root, "buyingPrice"),
            JsonBody.GetDecimal(root, "sellingPrice"),
            JsonBody.GetDecimal(root, "valuation"),
            ReadEans(root),
            JsonBody.GetBoolean(root, "generateCustomEan") ?? false,
            JsonBody.GetString(root, "mainEan"));

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (TrimmedManufacturerNumber is { Length: > Article.ManufacturerNumberMaxLength })
        {
            errors["manufacturerNumber"] = ["tooLong"];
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

        if (ValidateValuation(Valuation) is { } valuationError)
        {
            errors["valuation"] = [valuationError];
        }

        ValidateEans(errors);
        ValidateMainEan(errors);
        return errors;
    }

    /// <summary>The normalised <c>mainEan</c>, or <c>null</c>; call after <see cref="Validate"/> found no error.</summary>
    public string? NormalisedMainEan() => MainEan is null ? null : Ean.Normalise(MainEan).Ean;

    /// <summary>The normalised EANs in the order given; call after <see cref="Validate"/> found no error.</summary>
    public IReadOnlyList<string> NormalisedEans() => Eans.Select(e => Ean.Normalise(e).Ean!).ToList();

    /// <summary>Per entry: the normalisation error, or <c>duplicateInList</c> on the later of two equal EANs. For the list: <c>tooMany</c>, <c>customLimit</c>.</summary>
    private void ValidateEans(Dictionary<string, string[]> errors)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Eans.Count; i++)
        {
            var result = Ean.Normalise(Eans[i]);
            if (result.Error is { } error)
            {
                errors[$"eans[{i}]"] = [error];
            }
            else if (CustomerCards.IsCustomerNumber(result.Ean!))
            {
                errors[$"eans[{i}]"] = ["customerRange"];
            }
            else if (!seen.Add(result.Ean!))
            {
                errors[$"eans[{i}]"] = ["duplicateInList"];
            }
        }

        if (Eans.Count > MaxEans)
        {
            errors["eans"] = ["tooMany"];
        }
        else if (seen.Count(Ean.IsCustom) + (GenerateCustomEan ? 1 : 0) > 1)
        {
            errors["eans"] = ["customLimit"];
        }
    }

    /// <summary>
    /// <c>mainEan</c> when given: normalised like an <c>eans</c> entry (<c>invalidFormat</c>, <c>invalidLength</c>, <c>invalidCheckDigit</c>),
    /// then it must be in the list (<c>notInList</c>). Absent or <c>null</c> is valid.
    /// </summary>
    private void ValidateMainEan(Dictionary<string, string[]> errors)
    {
        if (MainEan is null)
        {
            return;
        }

        var result = Ean.Normalise(MainEan);
        if (result.Error is { } error)
        {
            errors["mainEan"] = [error];
        }
        else if (CustomerCards.IsCustomerNumber(result.Ean!))
        {
            errors["mainEan"] = ["customerRange"];
        }
        else if (!NormalisedEans().Contains(result.Ean!, StringComparer.Ordinal))
        {
            errors["mainEan"] = ["notInList"];
        }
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

    /// <summary>An entered price: greater than 0 and at most <see cref="MaxPrice"/>, at most two decimal places; absent is no error here. The range is checked first, so a value beyond the column is never written.</summary>
    private static string? ValidatePrice(decimal? price)
    {
        if (price is not { } value)
        {
            return null;
        }

        if (value is <= 0 or > MaxPrice)
        {
            return "outOfRange";
        }

        return value * 100 % 1 != 0 ? "tooManyDecimals" : null;
    }

    /// <summary>The optional "Bewertung": absent is valid; otherwise 0.00 to <see cref="MaxPrice"/>, at most two decimal places.</summary>
    private static string? ValidateValuation(decimal? valuation)
    {
        if (valuation is not { } value)
        {
            return null;
        }

        if (value is < 0 or > MaxPrice)
        {
            return "outOfRange";
        }

        return value * 100 % 1 != 0 ? "tooManyDecimals" : null;
    }

    /// <summary>The string entries of <c>eans</c>; anything else in the array is ignored.</summary>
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
