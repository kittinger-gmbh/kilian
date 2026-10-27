namespace Kilian.Api.Auth;

public static class RoleResolver
{
    /// <summary>
    /// Exactly one role: <c>Admin</c> wins (with a warning) when both are present; unknown values are ignored;
    /// no known value means no role (<c>null</c>).
    /// </summary>
    public static string? Resolve(IEnumerable<string> roleValues, ILogger logger)
    {
        var values = roleValues.ToHashSet(StringComparer.Ordinal);
        var admin = values.Contains(Roles.Admin);
        var user = values.Contains(Roles.User);
        if (admin && user)
        {
            logger.LogWarning("Token carries both the {Admin} and {User} role; resolving to {Admin}.", Roles.Admin, Roles.User, Roles.Admin);
        }

        return admin ? Roles.Admin : user ? Roles.User : null;
    }
}
