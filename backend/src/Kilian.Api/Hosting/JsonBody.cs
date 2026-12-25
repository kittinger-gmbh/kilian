using System.Text.Json;

namespace Kilian.Api.Hosting;

/// <summary>
/// Hand-read JSON request bodies (see POST /api/client-errors: a typed body parameter would add a content-type route
/// constraint, so the "/api/{**path}" fallback would answer 404 instead of 415). Reading is lenient: unknown properties
/// are ignored and a property of the wrong JSON type counts as absent, so it is reported as <c>required</c>.
/// </summary>
public static class JsonBody
{
    /// <summary>Request size limit of every body in the API.</summary>
    public const int MaxBytes = 16 * 1024;

    public static IResult UnsupportedMediaType() => Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

    /// <summary>400 with the field error <c>"" : invalidBody</c>.</summary>
    public static IResult InvalidBody() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["invalidBody"] });

    /// <summary>Returns the root object, or <c>null</c> when the body is not a JSON object (answer <see cref="InvalidBody"/>).</summary>
    public static async Task<JsonElement?> ReadObjectAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? GetString(JsonElement root, string name) =>
        Find(root, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static bool? GetBoolean(JsonElement root, string name) =>
        Find(root, name) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : null;

    /// <summary>A number beyond the range of <see cref="decimal"/> is out of range, not missing: it yields <see cref="decimal.MaxValue"/>.</summary>
    public static decimal? GetDecimal(JsonElement root, string name) =>
        Find(root, name) is { ValueKind: JsonValueKind.Number } value
            ? (value.TryGetDecimal(out var number) ? number : decimal.MaxValue)
            : null;

    /// <summary>
    /// The names among <paramref name="fixedProperties"/> that the body contains, whatever their value (even <c>null</c>).
    /// Update inputs refuse them with <c>notChangeable</c>.
    /// </summary>
    public static IReadOnlyList<string> PresentFixed(JsonElement root, params string[] fixedProperties) =>
        fixedProperties.Where(name => root.EnumerateObject().Any(p => p.NameEquals(name))).ToList();

    /// <summary>The names of the properties of <paramref name="root"/> that are not among <paramref name="known"/>, in body order (strict inputs refuse them with <c>unknownProperty</c>).</summary>
    public static IReadOnlyList<string> Unknown(JsonElement root, params string[] known) =>
        root.EnumerateObject().Select(p => p.Name).Where(name => !known.Contains(name, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();

    private static JsonElement? Find(JsonElement root, string name)
    {
        JsonElement? found = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals(name))
            {
                found = property.Value;
            }
        }

        return found;
    }
}
