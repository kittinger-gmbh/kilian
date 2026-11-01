using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.MovementReasons;

/// <summary>
/// The <c>MovementReasonInput</c> schema: request body for creating or changing a movement reason. Read by hand; the name is
/// nullable so that a missing value yields the code <c>required</c>. A missing <c>correctionDirection</c> means <c>both</c> when
/// creating and "unchanged" when changing.
/// </summary>
public sealed record MovementReasonInput(string? Name, string? CorrectionDirection)
{
    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>The parsed direction; <c>null</c> when missing or invalid (see <see cref="Validate"/>).</summary>
    [JsonIgnore]
    public CorrectionDirection? Direction => MovementReasons.CorrectionDirections.Parse(CorrectionDirection);

    /// <summary>Field name to error codes; empty when valid.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>(new NameInput(Name).Validate());
        if (CorrectionDirection is not null && Direction is null)
        {
            errors["correctionDirection"] = ["invalid"];
        }

        return errors;
    }
}
