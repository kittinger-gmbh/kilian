using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>
/// Request body for renaming a proceeds account. Only <c>name</c> can change; <c>accountNumber</c> and <c>taxRateId</c>
/// are refused with <c>notChangeable</c> whenever the body contains them, even with the current value.
/// </summary>
public sealed record ProceedsAccountUpdateInput(string? Name, [property: JsonIgnore] IReadOnlyList<string> NotChangeable)
{
    private static readonly string[] FixedProperties = ["accountNumber", "taxRateId"];

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    public static ProceedsAccountUpdateInput From(JsonElement root) =>
        new(JsonBody.GetString(root, "name"), JsonBody.PresentFixed(root, FixedProperties));

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var field in NotChangeable)
        {
            errors[field] = ["notChangeable"];
        }

        if (ProceedsAccountInput.ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        return errors;
    }
}
