namespace Kilian.Api.Hosting.TestAuth;

/// <summary>
/// Fence for the E2E-only test authentication (research R15). Test auth is active only when the environment
/// is <c>E2E</c> and <c>Testing__EnableTestAuth=true</c>. Inside Azure Container Apps (<c>CONTAINER_APP_NAME</c>
/// present) either switch aborts startup.
/// </summary>
public static class TestAuthGuard
{
    public const string E2EEnvironment = "E2E";

    /// <returns><c>true</c> when test auth must be enabled.</returns>
    /// <exception cref="InvalidOperationException">A test-auth switch is set inside Container Apps.</exception>
    public static bool Validate(IConfiguration configuration, string environmentName)
    {
        var switchOn = bool.TryParse(configuration["Testing:EnableTestAuth"], out var parsed) && parsed;
        var e2e = string.Equals(environmentName, E2EEnvironment, StringComparison.OrdinalIgnoreCase);
        var inContainerApps = !string.IsNullOrWhiteSpace(configuration["CONTAINER_APP_NAME"]);

        if (inContainerApps && (switchOn || e2e))
        {
            throw new InvalidOperationException(
                "Test authentication switches (Testing__EnableTestAuth or ASPNETCORE_ENVIRONMENT=E2E) must not be set " +
                "while running in Azure Container Apps (CONTAINER_APP_NAME is present).");
        }

        return switchOn && e2e;
    }
}
