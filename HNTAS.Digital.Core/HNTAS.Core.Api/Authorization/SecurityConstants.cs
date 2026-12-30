using Microsoft.AspNetCore.Authorization;

namespace HNTAS.Core.Api.Authorization
{
    public static class SecurityConstants
    {
        public static class Claims
        {
            public const string UserId = "userId";
            public const string RoleMapping = "roleMapping";
            public const string AuthorizationModel = "authorizationModel";
        }

        public static class AuthorizationModels
        {
            public const string Legacy = "Legacy";
            public const string RoleMappings = "RoleMappings";
        }

        public static class QueryParams
        {
            public const string OrgId = "orgId";
            public const string OrganisationId = "organisationId";
            public const string HnId = "hnId";
            public const string HeatNetworkId = "heatNetworkId";
        }

        public static class Policies
        {
            public const string CanAddOrganisation = "CanAddOrganisation";
            public const string CanAddHeatNetwork = "CanAddHeatNetwork";
            public const string CanAddInvitation = "CanAddInvitation";
        }
    }
}
