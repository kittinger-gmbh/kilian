namespace Kilian.Api.Hosting;

/// <summary>The one release version shared by the app, the API contract and telemetry (<c>RELEASE_VERSION</c>, else <c>dev</c>).</summary>
public static class ReleaseVersion
{
    public static string Current { get; } =
        Environment.GetEnvironmentVariable("RELEASE_VERSION") is { Length: > 0 } version ? version : "dev";
}
