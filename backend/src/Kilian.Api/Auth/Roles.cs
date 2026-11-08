namespace Kilian.Api.Auth;

/// <summary>The two Entra app role values Kilian knows (FR-007). Compared case-sensitively.</summary>
public static class Roles
{
    public const string Admin = "Admin";
    public const string User = "User";

    /// <summary>App role of the label connector's service principal (app-only token, research R7). Never a user role: <see cref="RoleResolver"/> ignores it.</summary>
    public const string LabelConnector = "LabelConnector";
}
