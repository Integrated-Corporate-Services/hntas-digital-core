using HNTAS.Core.Api.Configuration;
using HNTAS.Core.Api.Data.Models;
using HNTAS.Core.Api.Enums;
using HNTAS.Core.Api.Extensions;
using HNTAS.Core.Api.Helpers;
using HNTAS.Core.Api.Interfaces;
using HNTAS.Core.Api.Models;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using System.Data;

namespace HNTAS.Core.Api.Services
{
    public class UserService : IUserService
    {
        private readonly ILogger<UserService> _logger;
        private readonly IMongoCollection<User> _usersCollection;
        private readonly IMongoCollection<Organisation> _OrgCollection;
        private readonly IMongoCollection<Invitation> _invitationsCollection;
        private readonly IConfiguration _configuration;

        public UserService(
        IMongoDatabase mongoDatabase,
        IOptions<AWSDocDbSettings> dbSettings,
        ILogger<UserService> logger,
        IConfiguration configuration)
        {
            _logger = logger;
            _usersCollection = mongoDatabase.GetCollection<User>(dbSettings.Value.UsersCollectionName);
            _OrgCollection = mongoDatabase.GetCollection<Organisation>(dbSettings.Value.OrganisationsCollectionName);
            _invitationsCollection = mongoDatabase.GetCollection<Invitation>(dbSettings.Value.InvitationsCollectionName);
            _configuration = configuration;
            _logger.LogInformation("UserService initialized via Dependency Injection.");
        }

        public async Task<List<User>> GetAsync() =>
            await _usersCollection.Find(FilterDefinition<User>.Empty).ToListAsync();

        public async Task<User?> GetByIdAsync(string id) =>
            await _usersCollection.Find(u => u.Id == id).FirstOrDefaultAsync();

        public async Task<User?> GetByEmailAsync(string emailId) =>
        await _usersCollection.Find(u => u.EmailId == emailId.ToLower() && (u.OrgId != null || u.ActiveContributingOrgId != null)).FirstOrDefaultAsync();

        public async Task<User?> GetByUserOneLoginIdAsync(string oneLoginId) =>
            await _usersCollection.Find(u => u.OneLoginId == oneLoginId).FirstOrDefaultAsync();

        public async Task CreateAsync(User newUser) =>
            await _usersCollection.InsertOneAsync(newUser);

        public async Task UpdateAsync(string id, User updatedUser) =>
            await _usersCollection.ReplaceOneAsync(u => u.Id == id, updatedUser);

        public async Task RemoveAsync(string id) =>
            await _usersCollection.DeleteOneAsync(u => u.Id == id);

        public async Task<List<User>> GetRegisteredUsers(List<string> invitedEmails) =>
             await _usersCollection.Find(u => invitedEmails.Contains(u.EmailId)).ToListAsync();

        public async Task<List<User>> GetAssessorsByHnIdAsync(string hnId)
        {
            var filter = Builders<User>.Filter.ElemMatch(
                u => u.HnRoleMappings,
                mapping => mapping.HnId == hnId && mapping.Role == ContributorRole.Assessor
            );

            return await _usersCollection.Find(filter).ToListAsync();
        }

        public async Task<List<User>> GetUsersAssociatedByHnIdAsync(string hnId)
        {
            var filter = Builders<User>.Filter.ElemMatch(
                u => u.HnRoleMappings,
                mapping => mapping.HnId == hnId
            );

            return await _usersCollection.Find(filter).ToListAsync();
        }

        public async Task<User?> GetResponsiblePartyByHnIdAsync(string hnId)
        {

            // Filter to find the Organisation whose HnIds array contains the target hnId
            var orgFilter = Builders<Organisation>.Filter.AnyEq(o => o.HnIds, hnId);

            // Select only the RpUserId field to keep the query light
            var projection = Builders<Organisation>.Projection.Include(o => o.RpUserId);

            var organisation = await _OrgCollection
                                       .Find(orgFilter)
                                       .Project<Organisation>(projection)
                                       .FirstOrDefaultAsync();

            // Check if an organisation was found or if it has an RP assigned
            if (organisation == null || string.IsNullOrEmpty(organisation.RpUserId))
            {
                _logger.LogWarning("No organisation found for HN ID {HnId} or RpUserId is missing.", hnId);
                return null;
            }


            // Filter by the RpUserId from the organisation
            var userFilter = Builders<User>.Filter.Eq(u => u.Id, organisation.RpUserId);

            // *Optional secondary check*: Ensure the user also has the ResponsibleParty role
            var roleCheck = Builders<User>.Filter.AnyEq(u => u.Roles, UserRole.ResponsibleParty);

            var finalFilter = Builders<User>.Filter.And(userFilter, roleCheck);

            return await _usersCollection.Find(finalFilter).FirstOrDefaultAsync();
        }


        public async Task<List<User>> GetContributorsByHnIdAsync(string hnId)
        {
            var filter = Builders<User>.Filter.ElemMatch(
                u => u.HnRoleMappings,
                mapping => mapping.HnId == hnId
            );

            return await _usersCollection.Find(filter).ToListAsync();
        }

        public async Task<List<UserRoleDetailResponse>> GetHeatNetworkUsersWithRolesAsync(string hnId)
        {
            var pipeline = new[]
            {
                // 1. Unwind the HnRoleMappings array
                new BsonDocument("$unwind", new BsonDocument
                {
                    { "path", "$hnRoleMappings" },
                    { "preserveNullAndEmptyArrays", false }
                }),

                // 2. Match only mappings with the specified Heat Network ID
                new BsonDocument("$match", new BsonDocument("hnRoleMappings.hnId", hnId)),

                // 3. Project only the necessary fields
                new BsonDocument("$project", new BsonDocument
                {
                    { "userId", "$_id" },
                    { "firstName", 1 },
                    { "lastName", 1 },
                    { "emailId", 1 },
                    { "role", "$hnRoleMappings.role" }
                })
            };

            var results = await _usersCollection
                .Aggregate<BsonDocument>(pipeline)
                .ToListAsync();

            return results.Select(doc => new UserRoleDetailResponse
            {
                FullName = $"{StringFormatter.ToTitleCaseSingleWord(doc["firstName"].ToString())} {StringFormatter.ToTitleCaseSingleWord(doc["lastName"].ToString())}",
                UserId = doc["userId"].ToString(),
                EmailId = doc["emailId"].ToString(),
                RoleDescription = Enum.TryParse<ContributorRole>(doc["role"].ToString(), out var role) ? role.GetDescription() : "Unknown Role"
            }).ToList();
        }

        public async Task<UpdateResult> UpdateOrgIdAsync(string userId, string orgId)
                        {
            var filter = Builders<User>.Filter.Eq(u => u.Id, userId);

            var update = Builders<User>.Update.Set(u => u.ActiveContributingOrgId, orgId);

            return await _usersCollection.UpdateOneAsync(filter, update);
        }


        public async Task<List<User>> GetUsersByActiveContributingOrgIdAsync(string organisationId)
        {
            var filter = Builders<User>.Filter.Eq(u => u.ActiveContributingOrgId, organisationId);

            return await _usersCollection
                .Find(filter)
                .ToListAsync();
        }

        public async Task<User> GetUserByOrgIdAsync(string organisationId)
        {
            var filter = Builders<User>.Filter.Eq(u => u.OrgId, organisationId);

            return await _usersCollection
                .Find(filter)
                .FirstOrDefaultAsync();
        }

        public async Task<List<User>> GetActiveNetworkManagersByRpUserIdAsync(string rpUserId)
        {
            // find invitations where inviterUserId: ObjectId(rpUserId), invitedRoles: [ 'NetworkManager' ] and status: 'Accepted' , in that order
            ;            
            var networkManagerInvitations = await _invitationsCollection.Find(u =>
                u.InviterUserId == rpUserId &&
                u.InvitedRoles.Contains(ContributorRole.NetworkManager) &&
                u.Status == InvitationStatus.Accepted
            ).ToListAsync();
            var networkManagers = new List<User>();
            foreach(var invitation in networkManagerInvitations)
            {
                var user = await _usersCollection.Find(u => u.EmailId == invitation.InvitedEmail).FirstOrDefaultAsync();
                if (user != null && user.Status == UserStatus.Active)
                {
                    networkManagers.Add(user);
                }
            }
            return networkManagers;
        }

        public async Task<UserDetailsResult> GetUserWithDetailsAsync(string userId)
        {
            var userObjectId = ObjectId.Parse(userId);

            // 1. Define the specific $match stage for a single user ID
            var matchStage = new BsonDocument("$match", new BsonDocument("_id", userObjectId));

            // 2. Execute the common pipeline
            using (var cursor = GetUsersDetailsPipeline(matchStage))
            {
                return await cursor.FirstOrDefaultAsync();
            }

        }


        public async Task<List<UserDetailsResult>> GetUsersByInvitedEmailsWithDetailsAsync(List<string> invitedEmails)
        {
            // 1. Define the specific $match stage for multiple email IDs
            var matchStage = new BsonDocument("$match",
                new BsonDocument("emailId", new BsonDocument("$in", new BsonArray(invitedEmails))));

            using (var cursor = GetUsersDetailsPipeline(matchStage))
            {
                return await cursor.ToListAsync();
            }
        }

        public async Task UpdateUserNetwork(
            string userId,
            string hnId,
            ContributorRole role = ContributorRole.ResponsibleParty)
        {
            var filter = Builders<User>.Filter.Eq(u => u.Id, userId);

            var user = await _usersCollection
                .Find(filter)
                .FirstOrDefaultAsync();

            if (user == null)
            {
                _logger.LogWarning(
                    "UpdateUserNetwork: User not found. UserId={UserId}",
                    userId);

                return;
            }

            var useRoleMappings = _configuration.GetValue<bool>("FeatureFlags:UseRoleMappings");

            // New RoleMappings model
            if (useRoleMappings && user.RoleMappings?.Any() == true)
            {
                // RP and NM have organisation-level access.
                // No heat-network-specific mapping is required.
                if (role == ContributorRole.ResponsibleParty ||
                    role == ContributorRole.NetworkManager)
                {
                    _logger.LogInformation(
                        "Skipping heat network mapping for organisation-level role. UserId={UserId}",
                        userId);

                    return;
                }

                return;
            }

            // Legacy HnRoleMappings model
            user.HnRoleMappings ??= new List<HnRoleMapping>();

            bool mappingExists = user.HnRoleMappings.Any(x =>
                x.HnId == hnId &&
                x.Role == role);

            if (mappingExists)
                return;

            var update = Builders<User>.Update.AddToSet(
                u => u.HnRoleMappings,
                new HnRoleMapping
                {
                    HnId = hnId,
                    Role = role
                });

            var result = await _usersCollection.UpdateOneAsync(filter, update);

            _logger.LogInformation(
                "UpdateUserNetwork Matched={MatchedCount}, Modified={ModifiedCount}",
                result.MatchedCount,
                result.ModifiedCount);
        }

        // Check if the users have active status against Users collection, if not then update the status to Invited in the response object
        public async Task<List<InvitedUserDetailsResponse>> GetActiveInvitedUsers(List<InvitedUserDetailsResponse> users)
        {
            if (users == null || users.Count == 0)
            {
                return new List<InvitedUserDetailsResponse>();
            }

            var emails = users
                .Where(u => !string.IsNullOrWhiteSpace(u.EmailId))
                .Select(u => u.EmailId)
                .Distinct()
                .ToList();

            if (emails.Count == 0)
            {
                return users;
            }

            var activeEmails = await _usersCollection
                .Find(u => emails.Contains(u.EmailId) && u.Status == UserStatus.Active)
                .Project(u => u.EmailId)
                .ToListAsync();

            var activeEmailSet = new HashSet<string>(activeEmails, StringComparer.OrdinalIgnoreCase);

            foreach (var user in users)
            {
                if (string.IsNullOrWhiteSpace(user.EmailId) || !activeEmailSet.Contains(user.EmailId))
                {
                    user.Status = InvitationStatus.Invited.ToString();
                }
                else
                {
                    user.Status = UserStatus.Active.ToString();
                }
            }

            return users;
        }

        public async Task UpdateNotificationHistoryCountAsync(string userId, string orgId, int notificationHistoryCount)
        {
            var userFilter = Builders<User>.Filter.Eq(u => u.Id, userId);
            var orgEntryFilter = Builders<User>.Filter.ElemMatch(
                u => u.NotificationStats!,
                s => s.ContributingOrgId == orgId
            );

            // Ensure NotificationStats array exists
            await _usersCollection.UpdateOneAsync(
                Builders<User>.Filter.And(
                    userFilter,
                    Builders<User>.Filter.Or(
                        Builders<User>.Filter.Eq("notificationStats", BsonNull.Value),
                        Builders<User>.Filter.Exists("notificationStats", false)
                    )
                ),
                Builders<User>.Update.Set(u => u.NotificationStats, new List<NotificationStats>())
            );

            // Try update existing entry for this org
            var existingEntryFilter = Builders<User>.Filter.And(
                userFilter,
                orgEntryFilter
            );

            var now = DateTime.UtcNow;

            var updateExisting = Builders<User>.Update
                .Set("notificationStats.$.notificationHistoryCount", notificationHistoryCount)
                .Set("notificationStats.$.lastVisitedAt", now);

            var result = await _usersCollection.UpdateOneAsync(existingEntryFilter, updateExisting);
                
            // If no existing entry, append only when this org is still absent
            if (result.MatchedCount == 0)
            {
                var missingOrgEntryFilter = Builders<User>.Filter.And(
                    userFilter,
                    Builders<User>.Filter.Not(orgEntryFilter)
                );

                var addNew = Builders<User>.Update.Push(
                    u => u.NotificationStats!,
                    new NotificationStats
                    {
                        ContributingOrgId = orgId,
                        NotificationHistoryCount = notificationHistoryCount,
                        LastVisitedAt = now
                    });

                var appendResult = await _usersCollection.UpdateOneAsync(missingOrgEntryFilter, addNew);

                if (appendResult.ModifiedCount == 0)
                {
                    await _usersCollection.UpdateOneAsync(existingEntryFilter, updateExisting);
                }
            }
        }

        public async Task<int> GetNotificationHistoryCountAsync(string userId, string orgId)
        {
            var filter = Builders<User>.Filter.And(
                Builders<User>.Filter.Eq(u => u.Id, userId),
                Builders<User>.Filter.ElemMatch(
                    u => u.NotificationStats!,
                    s => s.ContributingOrgId == orgId
                )
            );

            var stats = await _usersCollection
                .Find(filter)
                .Project(u => u.NotificationStats)
                .FirstOrDefaultAsync();

            var orgStats = stats?.FirstOrDefault(s => s.ContributingOrgId == orgId);

            return orgStats?.NotificationHistoryCount ?? 0;
        }

        // --- Private Helper Method for Reusable Pipeline ---

        /// <summary>
        /// Executes the common MongoDB aggregation pipeline to fetch user details.
        /// </summary>
        private IAsyncCursor<UserDetailsResult> GetUsersDetailsPipeline(BsonDocument matchStage)
        {
            var pipeline = new List<BsonDocument>
            {
                // Dynamic filter stage
                matchStage,

                // Determine organisation lookup ID
                new BsonDocument("$addFields", new BsonDocument
                {
                    {
                        "organisationLookupId",
                        new BsonDocument("$cond", new BsonDocument
                        {
                            // Check whether the user has new RoleMappings
                            {
                                "if",
                                new BsonDocument("$gt", new BsonArray
                                {
                                    new BsonDocument("$size",
                                        new BsonDocument("$ifNull", new BsonArray
                                        {
                                            "$roleMappings",
                                            new BsonArray()
                                        })),
                                    0
                                })
                            },
                            {
                                "then",
                                new BsonDocument("$let", new BsonDocument
                                {
                                    {
                                        "vars",
                                        new BsonDocument
                                        {
                                            {
                                                "rpMapping",
                                                new BsonDocument("$arrayElemAt", new BsonArray
                                                {
                                                    new BsonDocument("$filter", new BsonDocument
                                                    {
                                                        { "input", "$roleMappings" },
                                                        { "as", "mapping" },
                                                        {
                                                            "cond",
                                                            new BsonDocument("$eq", new BsonArray
                                                            {
                                                                "$$mapping.role",
                                                                ContributorRole.ResponsibleParty.ToString()
                                                            })
                                                        }
                                                    }),
                                                    0
                                                })
                                            }
                                        }
                                    },
                                    {
                                        "in",
                                        new BsonDocument("$ifNull", new BsonArray
                                        {
                                            "$$rpMapping.orgId",
                                            "$activeContributingOrgId"
                                        })
                                    }
                                })
                            },
                            {
                                "else",
                                // Legacy logic
                                new BsonDocument("$cond", new BsonDocument
                                {
                                    {
                                        "if",
                                        new BsonDocument("$in", new BsonArray
                                        {
                                            UserRole.ResponsibleParty.ToString(),
                                            new BsonDocument("$ifNull", new BsonArray
                                            {
                                                "$roles",
                                                new BsonArray()
                                            })
                                        })
                                    },
                                    { "then", "$orgId" },
                                    { "else", "$activeContributingOrgId" }
                                })
                            }
                        })
                    }
                }),

                // Organisation lookup
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "organisations" },
                    { "localField", "organisationLookupId" },
                    { "foreignField", "orgId" },
                    { "as", "organisationDetails" }
                }),

                new BsonDocument("$unwind", new BsonDocument
                {
                    { "path", "$organisationDetails" },
                    { "preserveNullAndEmptyArrays", true }
                }),

                // Existing organisation heat networks
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "heat_networks" },
                    { "localField", "organisationDetails.hnIds" },
                    { "foreignField", "hnId" },
                    { "as", "organisationHeatNetworkDetails" }
                }),

                // Legacy HnRoleMappings lookup
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "heat_networks" },
                    { "localField", "hnRoleMappings.hnId" },
                    { "foreignField", "hnId" },
                    { "as", "mappedHeatNetworks" }
                }),

                // Invitations lookup
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "invitations" },
                    { "localField", "emailId" },
                    { "foreignField", "invitedEmail" },
                    { "as", "userInvitations" }
                }),

                // Specific heat networks from RoleMappings.HnId
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "heat_networks" },
                    { "localField", "roleMappings.hnId" },
                    { "foreignField", "hnId" },
                    { "as", "mappedRoleMappingHeatNetworks" }
                }),

                // Get ALL organisations referenced by RoleMappings
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "organisations" },
                    { "localField", "roleMappings.orgId" },
                    { "foreignField", "orgId" },
                    { "as", "roleMappingOrganisations" }
                }),

                // Get heat networks using organisations.hnIds
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "heat_networks" },
                    { "localField", "roleMappingOrganisations.hnIds" },
                    { "foreignField", "hnId" },
                    { "as", "roleMappingOrganisationHeatNetworks" }
                }),

                // Final projection
                new BsonDocument("$project", new BsonDocument
                {
                    { "_id", new BsonDocument("$toString", "$_id") },
                    { "oneloginId", 1 },
                    { "firstName", 1 },
                    { "lastName", 1 },
                    { "emailId", 1 },
                    { "jobTitle", 1 },
                    { "preferredContactType", 1 },
                    { "landlineNumber", 1 },
                    { "contactNumberExtension", 1 },

                    {
                        "mobileNumber",
                        new BsonDocument("$ifNull", new BsonArray
                        {
                            "$mobileNumber",
                            BsonNull.Value
                        })
                    },

                    { "roles", 1 },
                    { "status", 1 },
                    { "contributingOrganisations", 1 },
                    { "activeContributingOrgId", 1 },
                    { "workingOrgName", 1 },

                    // Accepted invitation roles
                    {
                        "invitedRoles",
                        new BsonDocument("$setUnion", new BsonArray
                        {
                            new BsonDocument("$reduce", new BsonDocument
                            {
                                {
                                    "input",
                                    new BsonDocument("$ifNull", new BsonArray
                                    {
                                        new BsonDocument("$map", new BsonDocument
                                        {
                                            {
                                                "input",
                                                new BsonDocument("$filter", new BsonDocument
                                                {
                                                    { "input", "$userInvitations" },
                                                    { "as", "invitation" },
                                                    {
                                                        "cond",
                                                        new BsonDocument("$and", new BsonArray
                                                        {
                                                            new BsonDocument("$eq", new BsonArray
                                                            {
                                                                "$$invitation.invitedOrgId",
                                                                "$organisationLookupId"
                                                            }),
                                                            new BsonDocument("$eq", new BsonArray
                                                            {
                                                                "$$invitation.status",
                                                                "Accepted"
                                                            })
                                                        })
                                                    }
                                                })
                                            },
                                            { "as", "invitation" },
                                            { "in", "$$invitation.invitedRoles" }
                                        }),
                                        new BsonArray()
                                    })
                                },
                                { "initialValue", new BsonArray() },
                                {
                                    "in",
                                    new BsonDocument("$concatArrays", new BsonArray
                                    {
                                        "$$value",
                                        new BsonDocument("$ifNull", new BsonArray
                                        {
                                            "$$this",
                                            new BsonArray()
                                        })
                                    })
                                }
                            }),
                            new BsonArray()
                        })
                    },

                    // Organisation projection
                    {
                        "organisation",
                        new BsonDocument("$cond", new BsonDocument
                        {
                            {
                                "if",
                                new BsonDocument("$eq", new BsonArray
                                {
                                    new BsonDocument("$ifNull", new BsonArray
                                    {
                                        "$organisationDetails",
                                        BsonNull.Value
                                    }),
                                    BsonNull.Value
                                })
                            },
                            { "then", BsonNull.Value },
                            {
                                "else",
                                new BsonDocument
                                {
                                    { "orgId", "$organisationDetails.orgId" },
                                    { "name", "$organisationDetails.name" },
                                    { "companiesHouseNumber", "$organisationDetails.companiesHouseNumber" },
                                    { "type", "$organisationDetails.type" },
                                    { "registeredAddress", "$organisationDetails.registeredAddress" },

                                    {
                                        "heatNetworks",
                                        new BsonDocument("$map", new BsonDocument
                                        {
                                            { "input", "$organisationHeatNetworkDetails" },
                                            { "as", "hn" },
                                            {
                                                "in",
                                                new BsonDocument
                                                {
                                                    { "hnId", "$$hn.hnId" },
                                                    { "name", "$$hn.name" },
                                                    { "location", "$$hn.location" }
                                                }
                                            }
                                        })
                                    }
                                }
                            }
                        })
                    },

                    // Legacy HnRoleMappings projection
                    {
                        "hnRoleMappings",
                        new BsonDocument("$map", new BsonDocument
                        {
                            {
                                "input",
                                new BsonDocument("$ifNull", new BsonArray
                                {
                                    "$hnRoleMappings",
                                    new BsonArray()
                                })
                            },
                            { "as", "mapping" },
                            {
                                "in",
                                new BsonDocument
                                {
                                    { "role", "$$mapping.role" },
                                    {
                                        "heatNetwork",
                                        new BsonDocument("$arrayElemAt", new BsonArray
                                        {
                                            new BsonDocument("$map", new BsonDocument
                                            {
                                                {
                                                    "input",
                                                    new BsonDocument("$filter", new BsonDocument
                                                    {
                                                        { "input", "$mappedHeatNetworks" },
                                                        { "as", "details" },
                                                        {
                                                            "cond",
                                                            new BsonDocument("$eq", new BsonArray
                                                            {
                                                                "$$details.hnId",
                                                                "$$mapping.hnId"
                                                            })
                                                        }
                                                    })
                                                },
                                                { "as", "matchedHn" },
                                                {
                                                    "in",
                                                    new BsonDocument
                                                    {
                                                        { "hnId", "$$matchedHn.hnId" },
                                                        { "name", "$$matchedHn.name" },
                                                        { "location", "$$matchedHn.location" },
                                                        { "orgId", "$$matchedHn.orgId" }
                                                    }
                                                }
                                            }),
                                            0
                                        })
                                    }
                                }
                            }
                        })
                    },

                    // New RoleMappings projection
                    {
                        "roleMappings",
                        new BsonDocument("$map", new BsonDocument
                        {
                            {
                                "input",
                                new BsonDocument("$ifNull", new BsonArray
                                {
                                    "$roleMappings",
                                    new BsonArray()
                                })
                            },
                            { "as", "mapping" },
                            {
                                "in",
                                new BsonDocument
                                {
                                    { "orgId", "$$mapping.orgId" },
                                    { "role", "$$mapping.role" },

                                    {
                                        "heatNetworks",
                                        new BsonDocument("$cond", new BsonDocument
                                        {
                                            // HnId == null: all networks from the organisation's hnIds
                                            {
                                                "if",
                                                new BsonDocument("$eq", new BsonArray
                                                {
                                                    new BsonDocument("$ifNull", new BsonArray
                                                    {
                                                        "$$mapping.hnId",
                                                        BsonNull.Value
                                                    }),
                                                    BsonNull.Value
                                                })
                                            },
                                            {
                                                "then",
                                                new BsonDocument("$map", new BsonDocument
                                                {
                                                    {
                                                        "input",
                                                        new BsonDocument("$filter", new BsonDocument
                                                        {
                                                            {
                                                                "input",
                                                                "$roleMappingOrganisationHeatNetworks"
                                                            },
                                                            { "as", "hn" },
                                                            {
                                                                "cond",
                                                                new BsonDocument("$in", new BsonArray
                                                                {
                                                                    "$$hn.hnId",

                                                                    // Get hnIds for this mapping's OrgId
                                                                    new BsonDocument("$reduce", new BsonDocument
                                                                    {
                                                                        {
                                                                            "input",
                                                                            new BsonDocument("$filter", new BsonDocument
                                                                            {
                                                                                {
                                                                                    "input",
                                                                                    "$roleMappingOrganisations"
                                                                                },
                                                                                { "as", "org" },
                                                                                {
                                                                                    "cond",
                                                                                    new BsonDocument("$eq", new BsonArray
                                                                                    {
                                                                                        "$$org.orgId",
                                                                                        "$$mapping.orgId"
                                                                                    })
                                                                                }
                                                                            })
                                                                        },
                                                                        { "initialValue", new BsonArray() },
                                                                        {
                                                                            "in",
                                                                            new BsonDocument("$concatArrays", new BsonArray
                                                                            {
                                                                                "$$value",
                                                                                new BsonDocument("$ifNull", new BsonArray
                                                                                {
                                                                                    "$$this.hnIds",
                                                                                    new BsonArray()
                                                                                })
                                                                            })
                                                                        }
                                                                    })
                                                                })
                                                            }
                                                        })
                                                    },
                                                    { "as", "hn" },
                                                    {
                                                        "in",
                                                        new BsonDocument
                                                        {
                                                            { "hnId", "$$hn.hnId" },
                                                            { "name", "$$hn.name" },
                                                            { "orgId", "$$mapping.orgId" }
                                                        }
                                                    }
                                                })
                                            },

                                            // HnId populated: only the specifically mapped network
                                            {
                                                "else",
                                                new BsonDocument("$map", new BsonDocument
                                                {
                                                    {
                                                        "input",
                                                        new BsonDocument("$filter", new BsonDocument
                                                        {
                                                            {
                                                                "input",
                                                                "$mappedRoleMappingHeatNetworks"
                                                            },
                                                            { "as", "hn" },
                                                            {
                                                                "cond",
                                                                new BsonDocument("$and", new BsonArray
                                                                {
                                                                    new BsonDocument("$eq", new BsonArray
                                                                    {
                                                                        "$$hn.hnId",
                                                                        "$$mapping.hnId"
                                                                    }),
                                                                    new BsonDocument("$in", new BsonArray
                                                                    {
                                                                        "$$hn.hnId",
                                                                        new BsonDocument("$reduce", new BsonDocument
                                                                        {
                                                                            {
                                                                                "input",
                                                                                new BsonDocument("$filter", new BsonDocument
                                                                                {
                                                                                    { "input", "$roleMappingOrganisations" },
                                                                                    { "as", "org" },
                                                                                    {
                                                                                        "cond",
                                                                                        new BsonDocument("$eq", new BsonArray
                                                                                        {
                                                                                            "$$org.orgId",
                                                                                            "$$mapping.orgId"
                                                                                        })
                                                                                    }
                                                                                })
                                                                            },
                                                                            { "initialValue", new BsonArray() },
                                                                            {
                                                                                "in",
                                                                                new BsonDocument("$concatArrays", new BsonArray
                                                                                {
                                                                                    "$$value",
                                                                                    new BsonDocument("$ifNull", new BsonArray
                                                                                    {
                                                                                        "$$this.hnIds",
                                                                                        new BsonArray()
                                                                                    })
                                                                                })
                                                                            }
                                                                        })
                                                                    })
                                                                })
                                                            }
                                                        })
                                                    },
                                                    { "as", "hn" },
                                                    {
                                                        "in",
                                                        new BsonDocument
                                                        {
                                                            { "hnId", "$$hn.hnId" },
                                                            { "name", "$$hn.name" },
                                                            { "orgId", "$$mapping.orgId" }
                                                        }
                                                    }
                                                })
                                            }
                                        })
                                    }
                                }
                            }
                        })
                    }
                })
            };

            return _usersCollection.Aggregate<UserDetailsResult>(pipeline);
        }
    }
}
