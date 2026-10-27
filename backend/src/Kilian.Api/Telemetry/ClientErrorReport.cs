using System.Text.RegularExpressions;

namespace Kilian.Api.Telemetry;

/// <summary>Frontend error report (request payload only, never stored). Validation rules: <c>data-model.md</c>.</summary>
public sealed record ClientErrorReport
{
    public const int MaxMessageLength = 1000;
    public const int MaxStackLength = 8000;
    public const int MaxRouteLength = 300;
    public const int MaxReleaseVersionLength = 64;

    private static readonly Regex TraceIdPattern = new("^[0-9a-f]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public required string Message { get; init; }

    public string? Stack { get; init; }

    public required string Route { get; init; }

    public required string ReleaseVersion { get; init; }

    public string? TraceId { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>Returns field name to error messages (camelCase field names); empty when valid.</summary>
    public IDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrEmpty(Message) || Message.Length > MaxMessageLength)
        {
            errors["message"] = [$"message is required and must be 1-{MaxMessageLength} characters."];
        }

        if (Stack is { Length: > MaxStackLength })
        {
            errors["stack"] = [$"stack must be at most {MaxStackLength} characters."];
        }

        if (!IsLocalPath(Route))
        {
            errors["route"] = [$"route is required and must be a local path (starting with a single '/') of at most {MaxRouteLength} characters."];
        }

        if (string.IsNullOrEmpty(ReleaseVersion) || ReleaseVersion.Length > MaxReleaseVersionLength)
        {
            errors["releaseVersion"] = [$"releaseVersion is required and must be at most {MaxReleaseVersionLength} characters."];
        }

        if (TraceId is not null && !TraceIdPattern.IsMatch(TraceId))
        {
            errors["traceId"] = ["traceId must be 32 lowercase hex characters."];
        }

        return errors;
    }

    private static bool IsLocalPath(string? route) =>
        route is { Length: > 0 and <= MaxRouteLength }
        && route[0] == '/'
        && (route.Length == 1 || (route[1] != '/' && route[1] != '\\'));
}
