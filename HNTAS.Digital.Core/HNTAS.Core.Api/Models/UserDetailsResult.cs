using HNTAS.Core.Api.Data.Models;
using HNTAS.Core.Api.Enums;
using HNTAS.Core.Api.Helpers;
using HNTAS.Core.Api.Models.Users;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System.Diagnostics.CodeAnalysis;

namespace HNTAS.Core.Api.Models
{
    [ExcludeFromCodeCoverage]
    public class UserDetailsResult
    {
        public string Id { get; set; }

        [BsonElement("oneloginId")]
        public string OneLoginId { get; set; }

        [BsonElement("firstName")]
        public string? FirstName { get; set; }

        [BsonElement("lastName")]
        public string? LastName { get; set; }

        public string? FullName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(FirstName) && string.IsNullOrWhiteSpace(LastName))
                    return null;

                var formattedFirst = StringFormatter.ToTitleCaseSingleWord(FirstName ?? "");
                var formattedLast = StringFormatter.ToTitleCaseSingleWord(LastName ?? "");

                return $"{formattedFirst} {formattedLast}".Trim();
            }
        }

        [BsonElement("emailId")]
        public string EmailId { get; set; }

        [BsonElement("jobTitle")]
        public string? JobTitle { get; set; }

        [BsonElement("preferredContactType")]
        public PreferredContactType? PreferredContactType { get; set; }

        [BsonElement("landlineNumber")]
        public string? LandlineNumber { get; set; }

        [BsonElement("contactNumberExtension")]
        public string? ContactNumberExtension { get; set; }

        [BsonElement("mobileNumber")]
        public string? MobileNumber { get; set; }

        [BsonElement("status")]
        public UserStatus Status { get; set; }

        [BsonElement("roles")]
        public List<UserRole>? Roles { get; set; }

        [BsonElement("organisation")]
        public OrganisationDetailResult? Organisation { get; set; }

        [BsonElement("hnRoleMappings")]
        public List<HnRoleMappingsUserResult>? HnRoleMappings { get; set; }

        [BsonElement("roleMappings")]
        public List<RoleMappingsUserResult>? RoleMappings { get; set; }

        [BsonElement("contributingOrganisations")]
        public List<string>? ContributingOrganisations { get; set; }
        [BsonElement("activeContributingOrgId")]
        public string? ActiveContributingOrgId { get; set; }
        [BsonElement("invitedRoles")]        
        public List<ContributorRole>? InvitedRoles { get; set; }

        [BsonElement("workingOrgName")]
        public string? WorkingOrgName { get; set; }
    }

    [ExcludeFromCodeCoverage]
    public class HnRoleMappingsUserResult
    {
        [BsonElement("heatNetwork")]
        public HeatNetworkUserResponse HeatNetwork { get; set; }

        [BsonElement("role")]
        public string Role { get; set; }
    }

    [ExcludeFromCodeCoverage]
    public class RoleMappingsUserResult
    {
        [BsonElement("orgId")]
        public string OrgId { get; set; } = null!;

        [BsonElement("heatNetworks")]
        public List<HeatNetworkSummaryResponse> HeatNetworks { get; set; } = new();

        [BsonElement("role")]
        public string Role { get; set; } = null!;
    }

    [ExcludeFromCodeCoverage]
    public class HeatNetworkSummaryResponse
    {
        [BsonElement("hnId")]
        public string HnId { get; set; } = string.Empty;

        [BsonElement("name")]
        public string Name { get; set; } = string.Empty;

        [BsonElement("orgId")]
        public string? OrgId { get; set; }

        // Expose EC details in the response DTO
        [BsonElement("ecDetails")]
        public ECDetails? ECDetails { get; set; }

        // Expose the structured address instead of a single location string
        [BsonElement("address")]
        public RegisteredAddress? Address { get; set; }
    }
}

