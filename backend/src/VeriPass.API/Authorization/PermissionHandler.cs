using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace VeriPass.API.Authorization;

public class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var permissions = context.User.FindAll("permission")
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v));

        var roles = context.User.Claims
            .Where(c =>
                (c.Type == ClaimTypes.Role || string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrWhiteSpace(c.Value))
            .Select(c => c.Value.Trim());

        // System Admin bypasses granular permission requirement
        if (roles.Any(r => string.Equals(r, "ADMIN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(r, "SYSTEM_ADMIN", StringComparison.OrdinalIgnoreCase))
            || permissions.Contains(requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
