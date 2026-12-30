using HNTAS.Core.Api.Authorization.Helpers;
using HNTAS.Core.Api.Authorization.Requirements;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization.Handlers
{
    public sealed class CreateInvitationRoleRequirementHandler
    : AuthorizationHandler<CreateInvitationRoleRequirement, InvitationAuthorizationResource>
    {
        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            CreateInvitationRoleRequirement requirement,
            InvitationAuthorizationResource resource)
        {
            if (string.IsNullOrWhiteSpace(resource.OrgId))
                return Task.CompletedTask;

            if (resource.InvitedRoles is null || resource.InvitedRoles.Count == 0)
                return Task.CompletedTask;

            // DDH and Contributor invitations require a heat network.
            if (resource.InvitedRoles.Any(role =>
                    role is ContributorRole.DesignatedDutyHolder
                        or ContributorRole.Contributor) &&
                string.IsNullOrWhiteSpace(resource.HnId))
            {
                return Task.CompletedTask;
            }

            if (AuthorizationClaimsHelper.IsLegacy(context.User))
            {
                context.Succeed(requirement);
                return Task.CompletedTask;
            }

            var mappings = AuthorizationClaimsHelper.GetRoleMappings(context.User);

            // Every requested invited role must be permitted by at least one matching RoleMapping
            var allAllowed = resource.InvitedRoles.All(invitedRole =>
            mappings.Any(m =>
                string.Equals(
                    m.OrgId,
                    resource.OrgId,
                    StringComparison.Ordinal) &&

                (
                    // RP and NM have organisation-level mappings.
                    // DDH and Contributor have heat-network-specific mappings (HnId is required).
                    (string.IsNullOrWhiteSpace(m.HnId) &&
                     (m.Role == UserRole.ResponsibleParty.ToString() ||
                      m.Role == UserRole.NetworkManager.ToString())) ||

                    (!string.IsNullOrWhiteSpace(resource.HnId) &&
                     string.Equals(
                         m.HnId,
                         resource.HnId,
                         StringComparison.Ordinal))
                ) &&

                CanInvite(m.Role, invitedRole)));

            if (allAllowed)
                context.Succeed(requirement);

            return Task.CompletedTask;
        }

        private static bool CanInvite(string inviterRoleRaw, ContributorRole invitedRole)
        {
            if (!Enum.TryParse<UserRole>(inviterRoleRaw, ignoreCase: true, out var inviterRole))
                return false;

            return (inviterRole, invitedRole) switch
            {
                (UserRole.ResponsibleParty, ContributorRole.NetworkManager or ContributorRole.DesignatedDutyHolder or ContributorRole.Contributor) => true,
                (UserRole.NetworkManager, ContributorRole.DesignatedDutyHolder or ContributorRole.Contributor) => true,
                (UserRole.DesignatedDutyHolder, ContributorRole.Contributor) => true,
                _ => false
            };
        }
    }
}
