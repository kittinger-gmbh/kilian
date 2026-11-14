using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Registers;

/// <summary>
/// Request body for creating or changing a register (contract <c>RegisterInput</c>). Validation returns error codes, not prose.
/// Only the shape is checked here (<c>required</c>, <c>tooLong</c>); location and account references are checked by the endpoint
/// (<c>notFound</c>, <c>inactive</c>, <c>accountKind</c>) under the register lock (research R6).
/// </summary>
public sealed record RegisterInput(string? Name, Guid? LocationId, Guid? AccountId)
{
    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent (code <c>required</c>).</summary>
    public static RegisterInput From(JsonElement root) =>
        new(
            JsonBody.GetString(root, "name"),
            Guid.TryParse(JsonBody.GetString(root, "locationId"), out var locationId) ? locationId : null,
            Guid.TryParse(JsonBody.GetString(root, "accountId"), out var accountId) ? accountId : null);

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (LocationId is null)
        {
            errors["locationId"] = ["required"];
        }

        if (AccountId is null)
        {
            errors["accountId"] = ["required"];
        }

        return errors;
    }

    /// <summary>Required and at most 100 characters, for an already trimmed name.</summary>
    internal static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        return name.Length > Register.NameMaxLength ? "tooLong" : null;
    }
}
