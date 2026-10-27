using Microsoft.AspNetCore.Authorization;

namespace Kilian.Api.Auth;

/// <summary>Requires the named permission, or any role at all when <paramref name="Permission"/> is <c>null</c>.</summary>
public sealed record PermissionRequirement(string? Permission) : IAuthorizationRequirement;

public sealed class PermissionAuthorizationHandler(ILogger<PermissionAuthorizationHandler> logger)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var role = RoleResolver.Resolve(context.User.FindAll("roles").Select(claim => claim.Value), logger);
        var allowed = requirement.Permission is null ? role is not null : Permissions.Has(role, requirement.Permission);
        if (allowed)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
