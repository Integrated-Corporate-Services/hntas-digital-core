using HNTAS.Core.Api.Enums;
using HNTAS.Core.Api.Models;

namespace HNTAS.Core.Api.Helpers
{
    public class UserNetworkHelper
    {
        private static readonly HashSet<UserRole> RolesGrantingFullAccess = new()
        {
            UserRole.ResponsibleParty,
            UserRole.NetworkManager
        };

        public static List<HeatNetworkUserResponse> GetAuthorizedNetworks(
            UserDetailsResult userDetails)
        {
            if (userDetails == null)
                return new List<HeatNetworkUserResponse>();

            // 1. New RoleMappings model
            if (userDetails.RoleMappings?.Any() == true)
            {
                return userDetails.RoleMappings
                    .Where(r => r.HeatNetworks != null)
                    .SelectMany(r => r.HeatNetworks.Select(hn => new HeatNetworkUserResponse
                    {
                        HnId = hn.HnId,
                        Name = hn.Name,
                        Role = r.Role,
                        OrgId = r.OrgId,
                        ECDetails = hn.ECDetails,
                        Address = hn.Address
                    }))
                    .GroupBy(hn => hn.HnId)
                    .Select(g => g.First())
                    .ToList();
            }

            // 2. Legacy HnRoleMappings
            if (userDetails.HnRoleMappings?.Count > 0)
            {
                return userDetails.HnRoleMappings
                    .Where(m => m.HeatNetwork != null)
                    .Select(m => new HeatNetworkUserResponse
                    {
                        HnId = m.HeatNetwork!.HnId,
                        Name = m.HeatNetwork.Name,
                        Role = m.Role,
                        ECDetails = m.HeatNetwork.ECDetails,
                        Address = m.HeatNetwork.Address,
                        OrgId = m.HeatNetwork.OrgId
                    })
                    .ToList();
            }

            // 3. Legacy full access (RP or Network Manager)
            bool hasFullAccess = userDetails.Roles?
                .Any(r => RolesGrantingFullAccess.Contains(r)) ?? false;

            if (hasFullAccess && userDetails.Organisation?.HeatNetworks != null)
            {
                return userDetails.Organisation.HeatNetworks.ToList();
            }

            // 4. No access or no networks found
            return new List<HeatNetworkUserResponse>();
        }
    }
}
