using HNTAS.Core.Api.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Diagnostics.CodeAnalysis;

namespace HNTAS.Core.Api.DataMigrations
{
    [ExcludeFromCodeCoverage]
    public class CreateMongoIndexes : IDataMigration
    {
        private readonly IMongoDatabase _mongoDatabase;
        private readonly AWSDocDbSettings _dbSettings;
        private readonly ILogger<CreateMongoIndexes> _logger;

        public CreateMongoIndexes(
            IMongoDatabase mongoDatabase,
            IOptions<AWSDocDbSettings> dbSettings,
            ILogger<CreateMongoIndexes> logger)
        {
            _mongoDatabase = mongoDatabase;
            _dbSettings = dbSettings.Value;
            _logger = logger;
        }

        public async Task RunAsync()
        {
            _logger.LogInformation("Starting MongoDB index creation migration.");

            await CreateIndexAsync(_dbSettings.AuditHeatNetworksCollectionName, "entityId", unique: false);
            await CreateIndexAsync(_dbSettings.AuditKpiSubmissionCollectionName, "submissionId", unique: false);
            await CreateIndexAsync(_dbSettings.HeatNetworksCollectionName, "hnId", unique: true);
            await CreateIndexAsync(_dbSettings.InvitationsCollectionName, "invitedEmail", unique: false);
            await CreateIndexAsync(_dbSettings.KPI_ConfigurationsCollectionName, "networkId", unique: true);
            await CreateIndexAsync(_dbSettings.OrganisationsCollectionName, "orgId", unique: true);
            await CreateIndexAsync(_dbSettings.NotificationHistoryCollectionName, "actorsId", unique: false);
            await CreateIndexAsync(_dbSettings.UsersCollectionName, "emailId", unique: true);
            await CreateIndexAsync(_dbSettings.AssessorsCollectionName, "email", unique: true);

            _logger.LogInformation("MongoDB index creation migration completed.");
        }

        private async Task CreateIndexAsync(string collectionName, string fieldName, bool unique)
        {
            await EnsureCollectionExistsAsync(collectionName);

            var collection = _mongoDatabase.GetCollection<BsonDocument>(collectionName);
            var expectedName = unique ? $"{collectionName}_{fieldName}_unique" : $"{collectionName}_{fieldName}_nonunique";

            var indexModel = new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending(fieldName),
                new CreateIndexOptions
                {
                    Name = expectedName,
                    Unique = unique
                });

            var indexName = await collection.Indexes.CreateOneAsync(indexModel);
            _logger.LogInformation(
                "Index '{IndexName}' ensured on collection '{CollectionName}' (field: '{FieldName}', unique: {Unique}).",
                indexName,
                collectionName,
                fieldName,
                unique);
        }

        private async Task EnsureCollectionExistsAsync(string collectionName)
        {
            try
            {
                await _mongoDatabase.CreateCollectionAsync(collectionName);
                _logger.LogInformation("Collection '{CollectionName}' created before index creation.", collectionName);
            }
            catch (MongoCommandException ex) when (ex.Code == 48 || ex.CodeName == "NamespaceExists")
            {
                _logger.LogDebug("Collection '{CollectionName}' already exists.", collectionName);
            }
        }
    }
}
