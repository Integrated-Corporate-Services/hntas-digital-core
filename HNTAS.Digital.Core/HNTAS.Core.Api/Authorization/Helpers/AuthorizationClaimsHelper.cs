using HNTAS.Core.Api.Enums;
using System.Security.Claims;
using System.Text.Json;


namespace HNTAS.Core.Api.Authorization.Helpers
{
    public sealed record InvitationAuthorizationResource(
         string OrgId,
         string? HnId,
         IReadOnlyCollection<ContributorRole> InvitedRoles);

    public sealed record RoleMappingClaim(string OrgId, string HnId, string Role);

    public static class AuthorizationClaimsHelper
    {
        public static bool IsLegacy(ClaimsPrincipal user) =>
            user.FindFirst(SecurityConstants.Claims.AuthorizationModel)?.Value == SecurityConstants.AuthorizationModels.Legacy;

        public static bool UsesRoleMappings(ClaimsPrincipal user) =>
            user.FindFirst(SecurityConstants.Claims.AuthorizationModel)?.Value == SecurityConstants.AuthorizationModels.RoleMappings;

        public static IReadOnlyList<RoleMappingClaim> GetRoleMappings(ClaimsPrincipal user) =>
            user.FindAll(SecurityConstants.Claims.RoleMapping)
                .Select(c => JsonSerializer.Deserialize<RoleMappingClaim>(c.Value))
                .Where(m => m is not null)
                .Cast<RoleMappingClaim>()
                .ToList();

        public static string? GetRouteOrQueryValue(HttpContext? context, params string[] keys)
        {
            if (context is null)
                return null;

            foreach (var key in keys)
            {
                if (context.GetRouteValue(key) is { } routeVal &&
                    !string.IsNullOrWhiteSpace(routeVal.ToString()))
                    return routeVal.ToString();

                if (context.Request.Query.TryGetValue(key, out var queryVal) &&
                    !string.IsNullOrWhiteSpace(queryVal))
                    return queryVal.ToString();
            }

            return null;
        }
    }

}
