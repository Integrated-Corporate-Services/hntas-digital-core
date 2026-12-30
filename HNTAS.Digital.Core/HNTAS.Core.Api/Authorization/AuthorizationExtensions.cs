using HNTAS.Core.Api.Authorization.Handlers;
using HNTAS.Core.Api.Authorization.Requirements;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization
{
    public static class AuthorizationExtensions
    {
        public static IServiceCollection AddApplicationAuthorization(this IServiceCollection services)
        {
            services.AddScoped<IAuthorizationHandler, RoleRequirementHandler>();
            services.AddScoped<IAuthorizationHandler, HeatNetworkRequirementHandler>();
            services.AddScoped<IAuthorizationHandler, CreateInvitationRoleRequirementHandler>();

            services.AddAuthorization(options =>
            {
                // Mapping your Role Matrix Image to Policies
                options.AddPolicy(SecurityConstants.Policies.CanAddOrganisation, p =>
                    p.AddRequirements(new RoleRequirement()));

                // Org-scoped (creating a heat network under an org)
                options.AddPolicy(SecurityConstants.Policies.CanAddHeatNetwork, p =>
                    p.RequireAuthenticatedUser()
                     .AddRequirements(
                         new HeatNetworkRequirement(UserRole.ResponsibleParty, UserRole.NetworkManager)));

                //Invitation-scoped (creating an invitation under an organisation or heat network)
                options.AddPolicy(SecurityConstants.Policies.CanAddInvitation, p =>
                    p.RequireAuthenticatedUser()
                     .AddRequirements(
                         new CreateInvitationRoleRequirement()));
            });

            return services;
        }
    }
}
