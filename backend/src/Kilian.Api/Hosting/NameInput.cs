using System.Text.Json.Serialization;

namespace Kilian.Api.Hosting;

/// <summary>
/// The <c>NameInput</c> schema: request body for creating or renaming a stock location or movement reason (FR-004, FR-007).
/// Read by hand; the name is nullable so that a missing value yields the code <c>required</c>.
/// </summary>
public sealed record NameInput(string? Name)
{
    /// <summary>Longest name in characters after trimming.</summary>
    public const int MaxLength = 100;

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Field name to error codes; empty when valid. At most one code for the name.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        var name = TrimmedName;
        if (string.IsNullOrEmpty(name))
        {
            errors["name"] = ["required"];
        }
        else if (name.Length > MaxLength)
        {
            errors["name"] = ["tooLong"];
        }
        else if (name.Any(char.IsControl))
        {
            errors["name"] = ["invalidCharacters"];
        }

        return errors;
    }
}
