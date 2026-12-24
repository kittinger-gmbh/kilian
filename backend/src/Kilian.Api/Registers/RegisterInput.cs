using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Registers;

/// <summary>
/// Request body for creating or changing a register (contract <c>RegisterInput</c>). Validation returns error codes, not prose.
/// Only the shape is checked here (<c>required</c>, <c>tooLong</c>); location and account references are checked by the endpoint
/// (<c>notFound</c>, <c>inactive</c>, <c>accountKind</c>) under the register lock (research R6).
/// </summary>
public sealed record RegisterInput(
    string? Name,
    Guid? LocationId,
    Guid? AccountId,
    [property: JsonIgnore] bool CardTerminalSent = false,
    Guid? CardTerminalId = null,
    Guid? ReceiptPrinterId = null,
    [property: JsonIgnore] bool ReceiptPrinterInvalid = false)
{
    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent (code <c>required</c>).</summary>
    public static RegisterInput From(JsonElement root)
    {
        // The receipt printer is optional: missing or null clears it; a value that is no id is invalid.
        var printer = root.TryGetProperty("receiptPrinterId", out var element) && element.ValueKind != JsonValueKind.Null ? element : (JsonElement?)null;
        var printerId = printer is { ValueKind: JsonValueKind.String } text && Guid.TryParse(text.GetString(), out var parsed) ? parsed : (Guid?)null;
        return new RegisterInput(
            JsonBody.GetString(root, "name"),
            Guid.TryParse(JsonBody.GetString(root, "locationId"), out var locationId) ? locationId : null,
            Guid.TryParse(JsonBody.GetString(root, "accountId"), out var accountId) ? accountId : null,
            root.TryGetProperty("cardTerminalId", out _),
            CardTerminalIdOf(root),
            printerId,
            printer is not null && printerId is null);
    }

    /// <summary>The terminal id of the body: <c>null</c> when absent or null (clears the terminal on an update); an id that is not a GUID is <see cref="Guid.Empty"/> (reported as <c>notFound</c>).</summary>
    private static Guid? CardTerminalIdOf(JsonElement root) =>
        JsonBody.GetString(root, "cardTerminalId") is { } text ? (Guid.TryParse(text, out var id) ? id : Guid.Empty) : null;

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

        if (ReceiptPrinterInvalid)
        {
            errors["receiptPrinterId"] = ["invalidValue"];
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
