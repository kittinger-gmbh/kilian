using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Categories;

/// <summary>
/// Request body for changing a category. <c>name</c> and <c>proceedsAccountId</c> can change; <c>parentId</c> is refused with
/// <c>notChangeable</c> whenever the body contains it, even with the current value.
/// </summary>
public sealed record CategoryUpdateInput(string? Name, Guid? ProceedsAccountId, [property: JsonIgnore] IReadOnlyList<string> NotChangeable, bool NoCustomerDiscount = false)
{
    private static readonly string[] FixedProperties = ["parentId"];

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    public static CategoryUpdateInput From(JsonElement root) =>
        new(
            JsonBody.GetString(root, "name"),
            Guid.TryParse(JsonBody.GetString(root, "proceedsAccountId"), out var accountId) ? accountId : null,
            JsonBody.PresentFixed(root, FixedProperties),
            JsonBody.GetBoolean(root, "noCustomerDiscount") ?? false);

    /// <summary>
    /// Field name to error codes; empty when valid. At most one code per field. <paramref name="accountRequired"/> is <c>false</c> only for
    /// the built-in category "Kommissionsware", which has no account (feature 017).
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Validate(bool accountRequired = true)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var field in NotChangeable)
        {
            errors[field] = ["notChangeable"];
        }

        if (CategoryInput.ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (accountRequired && ProceedsAccountId is null)
        {
            errors["proceedsAccountId"] = ["required"];
        }

        return errors;
    }
}
