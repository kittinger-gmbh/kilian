using System.Security.Claims;

namespace Kilian.Api.Auth;

/// <summary>The signed-in user as derived from the validated token. <c>Role</c> is <c>null</c> for accounts that are not enabled yet.</summary>
public sealed record CurrentUser(string Id, string DisplayName, string? Role, IReadOnlyList<string> Permissions)
{
    public static CurrentUser From(ClaimsPrincipal principal, ILogger logger)
    {
        var id = principal.FindFirst("oid")?.Value ?? string.Empty;
        var name = principal.FindFirst("name")?.Value;
        var displayName = string.IsNullOrWhiteSpace(name) ? principal.FindFirst("preferred_username")?.Value : name;
        var role = RoleResolver.Resolve(principal.FindAll("roles").Select(claim => claim.Value), logger);
        return new CurrentUser(id, displayName ?? string.Empty, role, Auth.Permissions.For(role));
    }
}
