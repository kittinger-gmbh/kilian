using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Printers;

/// <summary>
/// Request body for creating or renaming a printer (contract <c>PrinterInput</c>). Validation returns error codes, not prose
/// (data-model.md, "Validation codes"). The model is fixed after creation: the update path checks it with <see cref="ModelValue"/>.
/// </summary>
public sealed record PrinterInput(string? Name, string? Model)
{
    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent.</summary>
    public static PrinterInput From(JsonElement root) =>
        new(JsonBody.GetString(root, "name"), JsonBody.GetString(root, "model"));

    /// <summary>The model of the body, or <c>null</c> when it is missing or unknown.</summary>
    [JsonIgnore]
    public PrinterModel? ParsedModel => Enum.GetNames<PrinterModel>().Contains(Model, StringComparer.Ordinal)
        ? Enum.Parse<PrinterModel>(Model!)
        : null;

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        if (string.IsNullOrEmpty(Model))
        {
            errors["model"] = ["required"];
        }
        else if (ParsedModel is null)
        {
            errors["model"] = ["invalidValue"];
        }

        return errors;
    }

    /// <summary>Required and at most 60 characters, for an already trimmed name.</summary>
    internal static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        return name.Length > Printer.NameMaxLength ? "tooLong" : null;
    }
}
