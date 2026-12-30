using HNTAS.Core.Api.Enums;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System.Diagnostics.CodeAnalysis;

namespace HNTAS.Core.Api.Data.Models
{
    [ExcludeFromCodeCoverage]
    public class RoleMapping
    {
        [BsonElement("orgId")]
        public string OrgId { get; set; } = null!;

        [BsonElement("hnId")]
        public string? HnId { get; set; } 

        [BsonElement("role")]
        [BsonRepresentation(BsonType.String)]
        public UserRole Role { get; set; }
    }
}
