using MongoDB.Bson.Serialization.Attributes;

namespace HNTAS.Core.Api.Data.Models
{
    public class HeatPumpSystem
    {
        [BsonElement("id")]
        public string? Id { get; set; }
        [BsonElement("maximumHeatOutput")]
        public int? MaximumHeatOutput { get; set; }
    }
}
