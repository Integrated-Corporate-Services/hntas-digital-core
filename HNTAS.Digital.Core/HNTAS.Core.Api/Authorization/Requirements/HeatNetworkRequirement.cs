using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization.Requirements
{
    public class HeatNetworkRequirement : IAuthorizationRequirement
    {
        public IReadOnlyCollection<UserRole> AllowedRoles { get; }

        public HeatNetworkRequirement(params UserRole[] allowedRoles)
        {
            AllowedRoles = allowedRoles;
        }
    }
}
