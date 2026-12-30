using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization.Requirements
{
    public class RoleRequirement : IAuthorizationRequirement
    {
        public IReadOnlySet<UserRole> AllowedRoles { get; }

        public RoleRequirement(params UserRole[] allowedRoles)
        {
            AllowedRoles = allowedRoles.ToHashSet();
        }
    }
}
