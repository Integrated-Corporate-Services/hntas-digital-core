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
            var collection = _mongoDatabase.GetCollection<BsonDocument>(collectionName);
            var expectedName = unique ? $"{fieldName}_1_unique" : $"{fieldName}_1";

            var existingIndexesCursor = await collection.Indexes.ListAsync();
            var existingIndexes = await existingIndexesCursor.ToListAsync();

            var indexWithExpectedName = existingIndexes.FirstOrDefault(i =>
                string.Equals(GetIndexName(i), expectedName, StringComparison.Ordinal));

            if (indexWithExpectedName is not null)
            {
                var nameMatchesField = IsSingleFieldAscendingIndexOn(indexWithExpectedName, fieldName);
                var nameMatchesUnique = IsUniqueIndex(indexWithExpectedName) == unique;

                if (nameMatchesField && nameMatchesUnique)
                {
                    _logger.LogInformation(
                        "Index '{IndexName}' already exists on collection '{CollectionName}' with expected configuration. Skipping creation.",
                        expectedName,
                        collectionName);
                    return;
                }

                await collection.Indexes.DropOneAsync(expectedName);
                _logger.LogInformation(
                    "Dropped index '{IndexName}' on collection '{CollectionName}' due to configuration mismatch.",
                    expectedName,
                    collectionName);

                existingIndexes = existingIndexes
                    .Where(i => !string.Equals(GetIndexName(i), expectedName, StringComparison.Ordinal))
                    .ToList();
            }

            var conflictingFieldIndexes = existingIndexes
                .Where(i =>
                    IsSingleFieldAscendingIndexOn(i, fieldName) &&
                    !string.Equals(GetIndexName(i), "_id_", StringComparison.Ordinal) &&
                    IsUniqueIndex(i) != unique)
                .ToList();

            foreach (var conflictingIndex in conflictingFieldIndexes)
            {
                var conflictingName = GetIndexName(conflictingIndex);
                if (string.IsNullOrWhiteSpace(conflictingName))
                {
                    continue;
                }

                await collection.Indexes.DropOneAsync(conflictingName);
                _logger.LogInformation(
                    "Dropped conflicting index '{IndexName}' on collection '{CollectionName}' for field '{FieldName}' before recreating with updated configuration.",
                    conflictingName,
                    collectionName,
                    fieldName);
            }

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

        private static string? GetIndexName(BsonDocument indexDocument) =>
            indexDocument.TryGetValue("name", out var nameValue) ? nameValue.AsString : null;

        private static bool IsUniqueIndex(BsonDocument indexDocument) =>
            indexDocument.TryGetValue("unique", out var uniqueValue) && uniqueValue.ToBoolean();

        private static bool IsSingleFieldAscendingIndexOn(BsonDocument indexDocument, string fieldName)
        {
            if (!indexDocument.TryGetValue("key", out var keyValue) || keyValue is not BsonDocument keyDocument)
            {
                return false;
            }

            return keyDocument.ElementCount == 1 &&
                   keyDocument.TryGetValue(fieldName, out var sortOrder) &&
                   sortOrder == 1;
        }
    }
}
