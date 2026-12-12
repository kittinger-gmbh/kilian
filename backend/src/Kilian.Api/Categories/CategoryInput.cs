using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Categories;

/// <summary>Request body for creating a category. Validation returns error codes, not prose.</summary>
public sealed record CategoryInput(string? Name, Guid? ProceedsAccountId, Guid? ParentId, bool NoCustomerDiscount = false)
{
    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent. An absent parent means top-level.</summary>
    public static CategoryInput From(JsonElement root) =>
        new(
            JsonBody.GetString(root, "name"),
            Guid.TryParse(JsonBody.GetString(root, "proceedsAccountId"), out var accountId) ? accountId : null,
            Guid.TryParse(JsonBody.GetString(root, "parentId"), out var parentId) ? parentId : null,
            JsonBody.GetBoolean(root, "noCustomerDiscount") ?? false);

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (ProceedsAccountId is null)
        {
            errors["proceedsAccountId"] = ["required"];
        }

        return errors;
    }

    /// <summary>Shared by the create and the update input: required, tooLong, invalidCharacters for an already trimmed name. A " | " is allowed.</summary>
    internal static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        if (name.Length > Category.NameMaxLength)
        {
            return "tooLong";
        }

        return name.Any(char.IsControl) ? "invalidCharacters" : null;
    }
}
