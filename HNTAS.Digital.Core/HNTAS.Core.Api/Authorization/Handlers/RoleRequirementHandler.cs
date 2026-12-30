using HNTAS.Core.Api.Authorization.Helpers;
using HNTAS.Core.Api.Authorization.Requirements;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization.Handlers
{
    public sealed class RoleRequirementHandler : AuthorizationHandler<RoleRequirement>
    {
        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            RoleRequirement requirement)
        {
            // Registration: no existing role required.
            if (requirement.AllowedRoles.Count == 0)
            {
                context.Succeed(requirement);
                return Task.CompletedTask;
            }

            if (AuthorizationClaimsHelper.IsLegacy(context.User))
            {
                context.Succeed(requirement);
                return Task.CompletedTask;
            }

            if (!AuthorizationClaimsHelper.UsesRoleMappings(context.User))
                return Task.CompletedTask;

            var hasRole = AuthorizationClaimsHelper.GetRoleMappings(context.User)
                 .Any(m =>
                     Enum.TryParse<UserRole>(
                         m.Role,
                         ignoreCase: true,
                         out var role) &&
                     requirement.AllowedRoles.Contains(role));

            if (hasRole)
                context.Succeed(requirement);

            return Task.CompletedTask;
        }
    }
}
