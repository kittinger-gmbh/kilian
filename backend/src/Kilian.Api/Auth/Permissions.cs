namespace Kilian.Api.Auth;

/// <summary>
/// Code-defined permissions (research R4). <c>Admin</c> has every permission; <c>User</c> only those in <see cref="UserGrants"/>.
/// A new feature adds a constant here, to <see cref="All"/>, and to <see cref="UserGrants"/> when Users should have it.
/// </summary>
public static class Permissions
{
    public const string StartView = "sections.start.view";
    public const string ArticlesView = "sections.articles.view";
    public const string AdminView = "sections.admin.view";
    public const string VendorsView = "vendors.view";
    public const string VendorsManage = "vendors.manage";

    public static readonly IReadOnlyList<string> All = [StartView, ArticlesView, AdminView, VendorsView, VendorsManage];

    public static readonly IReadOnlyList<string> UserGrants = [StartView, VendorsView];

    /// <summary><c>has(user, p) = role == Admin || (role == User &amp;&amp; p ∈ UserGrants)</c>.</summary>
    public static bool Has(string? role, string permission) =>
        role == Roles.Admin || (role == Roles.User && UserGrants.Contains(permission));

    /// <summary>The effective permissions of a role; empty for no role.</summary>
    public static IReadOnlyList<string> For(string? role) => role switch
    {
        Roles.Admin => All,
        Roles.User => UserGrants,
        _ => [],
    };
}
