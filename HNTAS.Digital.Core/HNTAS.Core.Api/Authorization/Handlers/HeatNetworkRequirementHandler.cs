using HNTAS.Core.Api.Authorization.Helpers;
using HNTAS.Core.Api.Authorization.Requirements;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization.Handlers
{
    public sealed class HeatNetworkRequirementHandler
        : AuthorizationHandler<HeatNetworkRequirement>
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public HeatNetworkRequirementHandler(
            IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            HeatNetworkRequirement requirement)
        {
            // Preserve legacy authorisation behaviour.
            if (AuthorizationClaimsHelper.IsLegacy(context.User))
            {
                context.Succeed(requirement);
                return Task.CompletedTask;
            }

            if (!AuthorizationClaimsHelper.UsesRoleMappings(context.User))
                return Task.CompletedTask;

            var orgId = AuthorizationClaimsHelper.GetRouteOrQueryValue(
                _httpContextAccessor.HttpContext,
                SecurityConstants.QueryParams.OrgId,
                SecurityConstants.QueryParams.OrganisationId);

            if (string.IsNullOrWhiteSpace(orgId))
                return Task.CompletedTask;

            var hasAccess = AuthorizationClaimsHelper
                .GetRoleMappings(context.User)
                .Any(mapping =>
                    string.Equals(
                        mapping.OrgId,
                        orgId,
                        StringComparison.Ordinal) &&
                    Enum.TryParse<UserRole>(
                        mapping.Role,
                        ignoreCase: true,
                        out var role) &&
                    requirement.AllowedRoles.Contains(role));

            if (hasAccess)
                context.Succeed(requirement);

            return Task.CompletedTask;
        }
    }
}