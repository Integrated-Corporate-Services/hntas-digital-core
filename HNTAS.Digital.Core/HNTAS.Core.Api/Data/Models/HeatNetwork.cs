using HNTAS.Core.Api.Enums;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System.Diagnostics.CodeAnalysis;

namespace HNTAS.Core.Api.Data.Models
{
    [ExcludeFromCodeCoverage]
    public class HeatNetwork
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string? Id { get; set; }

        [BsonElement("uHnId")]
        public string? UHnId { get; set; }

        [BsonElement("hnId")]
        public string? HnId { get; set; }

        [BsonElement("orgId")]
        public string? OrgId { get; set; }

        [BsonElement("suppliesSixOrMoreUnits")]
        [BsonRepresentation(BsonType.String)]
        public bool? SuppliesSixOrMoreUnits { get; set; }

        [BsonElement("networkBuildStatus")]
        [BsonRepresentation(BsonType.String)]
        public NetworkBuildStatus? NetworkBuildStatus { get; set; }

        [BsonElement("energyCentreType")]
        [BsonRepresentation(BsonType.String)]
        public EnergyCentreType? EnergyCentreType { get; set; }

        [BsonElement("mainEnergyCentreName")]
        [BsonRepresentation(BsonType.String)]
        public string? MainEnergyCentreName { get; set; }

        [BsonElement("mainEnergyCentreStatus")]
        [BsonRepresentation(BsonType.String)]
        public MainEnergyCentreStatus? MainEnergyCentreStatus { get; set; }

        [BsonElement("name")]
        public string Name { get; set; } = string.Empty;
        [BsonElement("additionalDescription")]
        public string? AdditionalDescription { get; set; }

        [BsonElement("hasAddressAndPostcode")]
        [BsonRepresentation(BsonType.String)]
        public bool? HasAddressAndPostcode { get; set; }

        [BsonElement("address")]
        public RegisteredAddress? Address { get; set; }

        [BsonElement("ecDetails")]
        public ECDetails? ECDetails { get; set; }

        [BsonElement("pathway")]
        public string? Pathway { get; set; }

        [BsonElement("registrationSource")]
        [BsonRepresentation(BsonType.String)]
        public RegistrationSource RegistrationSource { get; set; }

        [BsonElement("heatNetworkType")]
        [BsonRepresentation(BsonType.String)]
        public HeatNetworkType HeatNetworkType { get; set; }

        [BsonElement("hasOwnEnergyCenter")]
        [BsonRepresentation(BsonType.String)]
        public bool HasOwnEnergyCenter { get; set; }

        [BsonElement("ecSuppliesOneCommunalBuilding")]
        [BsonRepresentation(BsonType.String)]
        public bool? EcSuppliesOneCommunalBuilding { get; set; }

        [BsonElement("heatNetworkConnections")]
        public HeatNetworkConnections? HeatNetworkConnections { get; set; }

        // --- Responsibility Questions ---
        [BsonElement("noOfResponsibleCommunalBuilding")]
        public int? NoOfResponsibleCommunalBuilding { get; set; }

        [BsonElement("noOfResponsibleDistrictNetwork")]
        public int? NoOfResponsibleDistrictNetwork { get; set; }

        [BsonElement("networkElements")]
        public NetworkElements? NetworkElements { get; set; }

        [BsonElement("soa")]
        public Soa? Soa { get; set; }

        [BsonElement("meteringAndMonitoringStrategy")]
        public MeteringAndMonitoringStrategy? MeteringAndMonitoringStrategy { get; set; }

        [BsonElement("assessmentPlan")]
        public AssessmentPlan? AssessmentPlan { get; set; }

        [BsonElement("designConstructionLog")]
        public DesignConstructionLog? DesignConstructionLog { get; set; }
        [BsonElement("ofgemUserEmailId")]
        public string? OfgemUserEmailId { get; set; }
        [BsonElement("ofgemImportedDate")]
        [BsonRepresentation(BsonType.DateTime)]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        public DateTime? OfgemImportedDate { get; set; }
        [BsonElement("isNetworkChangedSinceAuthenticated")]
        [BsonRepresentation(BsonType.String)]
        public bool? IsNetworkChangedSinceAuthenticated { get; set; }
        [BsonElement("createdBy")]
        public string CreatedBy { get; set; }

        [BsonElement("createdAt")]
        [BsonRepresentation(BsonType.DateTime)]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        public DateTime CreatedAt { get; set; }

        [BsonElement("phase")]
        public string? Phase { get; set; }
    }    
}
