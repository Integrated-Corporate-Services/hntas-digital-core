using HNTAS.Core.Api.Configuration;
using HNTAS.Core.Api.Data.Models;
using HNTAS.Core.Api.Enums;
using HNTAS.Core.Api.Helpers;
using HNTAS.Core.Api.Interfaces;
using HNTAS.Core.Api.Models;
using HNTAS.Core.Api.Models.Contributor;
using HNTAS.Core.Api.Models.Users;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Data;

namespace HNTAS.Core.Api.Services
{
    public class InvitationService : IInvitationService
    {
        private readonly IMongoCollection<Invitation> _invitationsCollection;
        private readonly ILogger<InvitationService> _logger;
        private readonly IUserService _userService;
        private readonly IHeatNetworkService _heatNetworkService;
        private readonly IAuditService _auditService;
        private readonly INotificationHistoryService _notificationHistoryService;
        private readonly IConfiguration _configuration;

        private readonly IOrganisationService _organisationService;

        public InvitationService(
        IMongoDatabase mongoDatabase,
        IOptions<AWSDocDbSettings> dbSettings,
        ILogger<InvitationService> logger,
        IUserService userService,
        IHeatNetworkService heatNetworkService,
        IAuditService auditService,
        INotificationHistoryService notificationHistoryService,
        IConfiguration configuration,
        IOrganisationService organisationService)
        {
            _logger = logger;
            _invitationsCollection = mongoDatabase.GetCollection<Invitation>(dbSettings.Value.InvitationsCollectionName);
            _logger.LogInformation("UserService initialized via Dependency Injection.");
            _userService = userService;
            _heatNetworkService = heatNetworkService;
            _auditService = auditService;
            _notificationHistoryService = notificationHistoryService;
            _configuration = configuration;
            _organisationService = organisationService;
        }

        // Get all invitations
        public async Task<List<Invitation>> GetAsync() =>
            await _invitationsCollection.Find(_ => true).ToListAsync();

        // Get invitation by ID
        public async Task<Invitation> GetByIdAsync(string id) =>
            await _invitationsCollection.Find(invitation => invitation.Id == id).FirstOrDefaultAsync();

        // Get invitations by InviterUserId
        public async Task<List<Invitation>> GetByInviterUserIdAsync(string inviterUserId) =>
            await _invitationsCollection.Find(invitation => invitation.InviterUserId == inviterUserId).ToListAsync();

        public async Task<List<Invitation>> GetInvitedDdhAndContributorsForOrgAsync(string invitedOrgId) =>
            await _invitationsCollection.Find(invitation => invitation.InvitedOrgId == invitedOrgId && invitation.Status == InvitationStatus.Accepted && (invitation.InvitedRoles.Contains(ContributorRole.DesignatedDutyHolder) || invitation.InvitedRoles.Contains(ContributorRole.Contributor))).ToListAsync();

        // Create a new invitation
        public async Task CreateAsync(Invitation newInvitation) =>
            await _invitationsCollection.InsertOneAsync(newInvitation);

        // Update an existing invitation
        public async Task UpdateAsync(string id, Invitation updatedInvitation) =>
            await _invitationsCollection.ReplaceOneAsync(invitation => invitation.Id == id, updatedInvitation);

        // Remove an invitation by ID
        //public async Task RemoveAsync(string id) =>
        //    await _invitationsCollection.DeleteOneAsync(invitation => invitation.Id == id);

        public async Task<Invitation> GetByEmailAsync(string invitedEmail, string hnId) =>
          await _invitationsCollection
              .Find(invitation =>
                  invitation.InvitedEmail == invitedEmail &&
                  invitation.InvitedHnId == hnId &&
                  invitation.Status == Enums.InvitationStatus.Invited)
              .SortByDescending(invitation => invitation.InvitedAt)
              .FirstOrDefaultAsync();

        public async Task<List<Invitation>> GetByEmailsAndHnIdAsync(List<string> invitedEmails, string hnId) =>
             await _invitationsCollection
                .Find(invitation =>
                    invitedEmails.Contains(invitation.InvitedEmail) &&
                    invitation.InvitedHnId == hnId &&
                    invitation.Status == Enums.InvitationStatus.Accepted)
                .ToListAsync();

        public async Task<List<InvitedUserDetailsResponse>> GetInvitedUsersAsRegisteredAsync(string inviterUserId)
        {
            var inviterObjectId = ObjectId.Parse(inviterUserId);

            var pipeline = new[]
            {
                // Match invitations sent by the specified user
                new BsonDocument("$match", new BsonDocument("inviterUserId", inviterObjectId)),

                // Lookup heat network name using invitedHnId
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "heat_networks" },
                    { "localField", "invitedHnId" },
                    { "foreignField", "hnId" },
                    { "as", "heatNetworkDetails" }
                }),

                // Sort by invitedAt descending
                new BsonDocument("$sort", new BsonDocument("invitedAt", -1)),

                // Project into RegisteredUserResponse shape
                new BsonDocument("$project", new BsonDocument
                {
                    { "_id", new BsonDocument("$toString", "$_id") },
                    { "name", new BsonDocument("$concat", new BsonArray { "$firstName", " ", "$lastName" }) },
                    { "emailId", "$invitedEmail" },
                    { "invitedAt", "$invitedAt" },
                    { "status", new BsonDocument("$toString", "$status") },
                    { "roles", new BsonDocument("$map", new BsonDocument
                        {
                            { "input", "$invitedRoles" },
                            { "as", "role" },
                            { "in", new BsonDocument("$toString", "$$role") }
                        })
                    },
                    { "heatNetworks", new BsonDocument("$map", new BsonDocument
                        {
                            { "input", "$heatNetworkDetails" },
                            { "as", "hn" },
                            { "in", new BsonDocument
                                {
                                    { "hnId", "$$hn.hnId" },
                                    { "name", "$$hn.name" }
                                }
                            }
                        })
                    }
                })
            };

            return await _invitationsCollection
                .Aggregate<InvitedUserDetailsResponse>(pipeline)
                .ToListAsync();
        }

        public async Task<(List<InvitedUserDetailsResponse> items, long totalCount)> GetInvitedUsersByRolesAsync(
            string inviterOrgId,
            string invitedEmailId,
            List<UserRole> invitedRoles,
            int pageNumber,
            int pageSize,
            string sortBy,
            string sortDirection)
        {
            if (pageNumber < 1)
            {
                pageNumber = 1;
            }

            if (pageSize < 1)
            {
                pageSize = 10;
            }

            if (invitedRoles == null || invitedRoles.Count == 0)
            {
                throw new ArgumentException(
                    "At least one user role must be provided.",
                    nameof(invitedRoles));
            }

            // Convert user roles to strings for MongoDB filtering
            var roleNames = invitedRoles
                .Select(role => role.ToString())
                .ToList();

            var filter = new BsonDocument
            {
                { "invitedOrgId", inviterOrgId },
                { "invitedEmail", invitedEmailId },
                {
                    "invitedRoles",
                    new BsonDocument("$in", new BsonArray(roleNames))
                }
            };

            var pipeline = new[]
            {
                // Match invitations by organisation, email and roles
                new BsonDocument("$match", filter),

                // Lookup heat network details
                new BsonDocument("$lookup", new BsonDocument
                {
                    { "from", "heat_networks" },
                    { "localField", "invitedHnId" },
                    { "foreignField", "hnId" },
                    { "as", "heatNetworkDetails" }
                }),

                // Sort
                new BsonDocument("$sort",
                    new BsonDocument(
                        sortBy,
                        string.Equals(
                            sortDirection,
                            "asc",
                            StringComparison.OrdinalIgnoreCase) ? 1 : -1)),

                // Pagination
                new BsonDocument("$skip", (pageNumber - 1) * pageSize),
                new BsonDocument("$limit", pageSize),

                // Projection
                new BsonDocument("$project", new BsonDocument
                {
                    {
                        "_id",
                        new BsonDocument("$toString", "$_id")
                    },
                    {
                        "name",
                        new BsonDocument("$trim",
                            new BsonDocument("input",
                                new BsonDocument("$concat",
                                    new BsonArray
                                    {
                                        new BsonDocument("$ifNull",
                                            new BsonArray { "$firstName", "" }),
                                        " ",
                                        new BsonDocument("$ifNull",
                                            new BsonArray { "$lastName", "" })
                                    })))
                    },
                    {
                        "emailId",
                        "$invitedEmail"
                    },
                    {
                        "invitedAt",
                        "$invitedAt"
                    },
                    {
                        "status",
                        new BsonDocument("$toString", "$status")
                    },
                    {
                        "roles",
                        new BsonDocument("$map", new BsonDocument
                        {
                            { "input", "$invitedRoles" },
                            { "as", "role" },
                            {
                                "in",
                                new BsonDocument("$toString", "$$role")
                            }
                        })
                    },
                    {
                        "heatNetworks",
                        new BsonDocument("$map", new BsonDocument
                        {
                            { "input", "$heatNetworkDetails" },
                            { "as", "hn" },
                            {
                                "in",
                                new BsonDocument
                                {
                                    { "hnId", "$$hn.hnId" },
                                    { "name", "$$hn.name" }
                                }
                            }
                        })
                    }
                })
            };

            // Get total count
            var totalCount = await _invitationsCollection
                .CountDocumentsAsync(filter);

            // Get paginated invitations
            var items = await _invitationsCollection
                .Aggregate<InvitedUserDetailsResponse>(pipeline)
                .ToListAsync();

            return (items, totalCount);
        }

        // Get invitation by invitedEmailId, invitedHnId, invitedRole
        public async Task<Invitation> GetByInvitedDetailsAsync(string invitedEmailId, string invitedHnId, ContributorRole invitedRole) =>
            await _invitationsCollection.Find(invitation => invitation.InvitedEmail == invitedEmailId && invitation.InvitedHnId == invitedHnId && invitation.InvitedRoles.Contains(invitedRole) && invitation.Status == Enums.InvitationStatus.Accepted).FirstOrDefaultAsync();

        public async Task<Invitation> GetByInvitedDetailsAsync(string invitedEmailId, string invitedOrgId, string invitedHnId, ContributorRole invitedRole) =>
            await _invitationsCollection.Find(invitation => invitation.InvitedEmail == invitedEmailId && invitation.InvitedOrgId == invitedOrgId && invitation.InvitedHnId == invitedHnId && invitation.InvitedRoles.Contains(invitedRole) && invitation.Status == Enums.InvitationStatus.Accepted).FirstOrDefaultAsync();

        public async Task<Invitation> GetByInvitedEmailAsync(string invitedEmailId) =>
            await _invitationsCollection.Find(invitation => invitation.InvitedEmail == invitedEmailId).FirstOrDefaultAsync();

        public async Task<Invitation> GetByInvitedEmailAndOrgAsync(string invitedEmailId, string invitedOrgId) =>
            await _invitationsCollection.Find(invitation => invitation.InvitedEmail == invitedEmailId && invitation.InvitedOrgId == invitedOrgId).FirstOrDefaultAsync();

        public async Task<AcceptInvitationResult> AcceptAsync(InvitedUserRequest request)
        {
            var invitation = await GetByIdAsync(request.InvitationId);

            if (invitation == null)
                return AcceptInvitationResult.NotFound();

            // Mark accepted
            invitation.Status = InvitationStatus.Accepted;
            invitation.AcceptedAt = DateTime.UtcNow;

            // If invitedRole is Network Manager
            //  - contributing org added
            //  - each rp's dashboard should reflect the nm
            //  - all hns of all invited orgId are added to hnMapping         
            // (taken care of in the same code as in else part)

            // Else

            // Retrieve invited user and the hnId that they are invited for
            var invitedUser = await _userService.GetByUserOneLoginIdAsync(request.OneLoginId);
            var heatNetwork = await _heatNetworkService.GetByHnIdAsync(invitation.InvitedHnId!);
            // HnId can be null in case of network manager, they will have invited orgId - check and fix

           
            // User exists
            if (invitedUser != null)
            {
                invitedUser.ActiveContributingOrgId = invitation.InvitedOrgId;
                invitedUser.WorkingOrgName = invitation.InvitedOrgName;
                invitedUser.FirstName = string.IsNullOrEmpty(invitedUser.FirstName) ? invitation.FirstName : invitedUser.FirstName;
                invitedUser.LastName = string.IsNullOrEmpty(invitedUser.LastName) ? invitation.LastName : invitedUser.LastName;
                invitedUser.JobTitle = string.IsNullOrEmpty(invitedUser.JobTitle) ? invitation.JobTitle : invitedUser.JobTitle;

                await UpdateExistingUser(invitedUser, invitation, heatNetwork);
                // update invitation after user is successfully updated
                await UpdateAsync(invitation.Id, invitation);
                return AcceptInvitationResult.Updated(invitedUser.Id!);
            }

            // New user created
            var newUser = await CreateUser(request, invitation, heatNetwork);
            // update invitation after user is successfully created
            await UpdateAsync(invitation.Id, invitation);

            return AcceptInvitationResult.Created(newUser.Id!);
        }

        public async Task<User> CreateUser(
        InvitedUserRequest request,
        Invitation invitation,
        HeatNetwork heatNetwork)
        {
            var user = await BuildUserFromInvitation(request, invitation);
            var userId = _userService.CreateAsync(user);

            await PostActions(invitation, user, heatNetwork);

            return user;
        }

        public async Task UpdateExistingUser(
            User user,
            Invitation invitation,
            HeatNetwork heatNetwork)
        {

            bool useRoleMappings = _configuration.GetValue<bool>(
                "FeatureFlags:UseRoleMappings");

            if (useRoleMappings && user.RoleMappings?.Any() == true)
            {
                // New RoleMappings model
                AddRoleMappings(user, invitation);
            }
            else
            {
                AddRoles(user, invitation);
                await AddHnMapping(user, invitation);
            }

            AddOrganisation(user, invitation);

            await _userService.UpdateAsync(user.Id!, user);

            await PostActions(invitation, user, heatNetwork);
        }

        private void AddRoleMappings(User user, Invitation invitation)
        {
            user.RoleMappings ??= new List<RoleMapping>();

            foreach (var invitedRole in invitation.InvitedRoles)
            {
                var role = Enum.Parse<UserRole>(invitedRole.ToString());

                bool isOrganisationLevelRole = role is
                    UserRole.ResponsibleParty or
                    UserRole.NetworkManager;

                string? hnId = isOrganisationLevelRole
                    ? null
                    : invitation.InvitedHnId;

                if (!isOrganisationLevelRole && string.IsNullOrWhiteSpace(hnId))
                {
                    throw new InvalidOperationException(
                        $"Heat network ID is required for role {role}.");
                }

                bool mappingExists = user.RoleMappings.Any(r =>
                    r.OrgId == invitation.InvitedOrgId &&
                    r.HnId == hnId &&
                    r.Role == role);

                if (!mappingExists)
                {
                    user.RoleMappings.Add(new RoleMapping
                    {
                        OrgId = invitation.InvitedOrgId,
                        HnId = hnId,
                        Role = role
                    });
                }
            }
        }


        public async Task AddHnMapping(User user, Invitation invitation)
        {
            user.HnRoleMappings ??= new List<HnRoleMapping>();

            if (invitation.InvitedRoles.Contains(ContributorRole.NetworkManager))
            {
                var inviterRpDetails = await _userService.GetByIdAsync(
                    invitation.InviterUserId);

                if (inviterRpDetails == null)
                    return;

                var hnIds = new HashSet<string>();

                // Case 1: Legacy RP using HnRoleMappings
                if (inviterRpDetails.HnRoleMappings?.Any() == true)
                {
                    foreach (var mapping in inviterRpDetails.HnRoleMappings)
                    {
                        hnIds.Add(mapping.HnId);
                    }
                }
                // Case 2: New RP using RoleMappings
                else if (inviterRpDetails.RoleMappings?.Any() == true)
                {
                    var rpOrgId = inviterRpDetails.RoleMappings.FirstOrDefault(x => x.Role == UserRole.ResponsibleParty)?.OrgId;

                    if (!string.IsNullOrEmpty(rpOrgId))
                    {
                        var organisation = await _organisationService
                            .GetByOrgIdAsync(rpOrgId);

                        if (organisation?.HnIds != null)
                        {
                            foreach (var hnId in organisation.HnIds)
                            {
                                hnIds.Add(hnId);
                            }
                        }
                    }
                }

                // Add legacy HnRoleMappings for invited NM
                foreach (var hnId in hnIds)
                {
                    bool exists = user.HnRoleMappings.Any(x =>
                        x.HnId == hnId &&
                        x.Role == ContributorRole.NetworkManager);

                    if (!exists)
                    {
                        user.HnRoleMappings.Add(new HnRoleMapping
                        {
                            HnId = hnId,
                            Role = ContributorRole.NetworkManager
                        });
                    }
                }
            }
            else
            {
                if (string.IsNullOrEmpty(invitation.InvitedHnId))
                    return;

                foreach (var role in invitation.InvitedRoles)
                {
                    bool exists = user.HnRoleMappings.Any(x =>
                        x.HnId == invitation.InvitedHnId &&
                        x.Role == role);

                    if (!exists)
                    {
                        user.HnRoleMappings.Add(new HnRoleMapping
                        {
                            HnId = invitation.InvitedHnId,
                            Role = role
                        });
                    }
                }
            }
        }

        public void AddOrganisation(User user, Invitation invitation)
        {
            // Error!
            if (invitation.InvitedOrgId == null)
                return;

            user.ContributingOrganisations ??= new List<string>();

            if (!user.ContributingOrganisations.Contains(invitation.InvitedOrgId))
            {
                user.ContributingOrganisations.Add(invitation.InvitedOrgId);
            }
        }

        public void AddRoles(User user, Invitation invitation)
        {
            if (invitation.InvitedRoles == null)
                return;

            user.Roles ??= new List<UserRole>();
            var invitedRoles = MapAndFilterRoles(invitation.InvitedRoles);
            // If the user doesn't already have the role, add it
            foreach (var role in invitedRoles)
            {
                if (!user.Roles.Contains(role))
                    user.Roles.Add(role);
            }
        }


        public async Task PostActions(Invitation invitation, User user, HeatNetwork heatNetwork)
        {
            await AuditLogs(invitation, user.Id!, heatNetwork);
            await NotificationHistoryForAcceptingInvite(invitation, user, heatNetwork);
        }

        public async Task<User> BuildUserFromInvitation(InvitedUserRequest request, Invitation invitation)
        {
            var user = new User
            {
                OneLoginId = request.OneLoginId,
                EmailId = invitation.InvitedEmail,
                FirstName = invitation.FirstName,
                LastName = invitation.LastName,
                JobTitle = invitation.JobTitle,
                Status = UserStatus.Active,
                ActiveContributingOrgId = invitation.InvitedOrgId,
                ContributingOrganisations = new List<string> { invitation.InvitedOrgId },
                //OrgId = invitation.InvitedOrgId,
                WorkingOrgName = invitation.InvitedOrgName,
                CreatedAt = DateTime.UtcNow
            };

            bool useRoleMappings = _configuration.GetValue<bool>(
                "FeatureFlags:UseRoleMappings");

            if (useRoleMappings)
            {
                // New RoleMappings model
                AddRoleMappings(user, invitation);
            }
            else
            {
                // Legacy Roles and HnRoleMappings model
                // In case of all roles except Network Manager
                if (invitation.InvitedHnId != null)
                {
                    user.HnRoleMappings = new List<HnRoleMapping>
                    {
                        new HnRoleMapping
                        {
                            HnId = invitation.InvitedHnId,
                            Role = invitation.InvitedRoles.FirstOrDefault()
                        }
                    };
                }
                else
                {
                    await AddHnMapping(user, invitation);
                }

                user.Roles = MapAndFilterRoles(invitation.InvitedRoles);
            }

            return user;
        }

        public async Task<List<Invitation>> GetNetworkManagersByInviterUserId(string userId)
        {
            // draw invitations by GetByInviterUserIdAsync
            var invitations = await GetByInviterUserIdAsync(userId);
            // filter out network managers
            var networkManagerInvitationEmails = invitations
                .Where(i => i.InvitedRoles != null && i.InvitedRoles.Contains(ContributorRole.NetworkManager))
                .Select(i => i.InvitedEmail).Distinct().ToList();
            var networkManagerInvitations = invitations
            .Where(i => networkManagerInvitationEmails.Contains(i.InvitedEmail))
            .ToList();
            return networkManagerInvitations;
        }

        public static readonly Dictionary<ContributorRole, UserRole> RoleMapping =
        new Dictionary<ContributorRole, UserRole>
        {
            { ContributorRole.DesignatedDutyHolder, UserRole.DesignatedDutyHolder },
            { ContributorRole.Contributor, UserRole.Contributor },
            { ContributorRole.Assessor, UserRole.Assessor },
            { ContributorRole.Certifier, UserRole.Certifier },
            { ContributorRole.NetworkManager, UserRole.NetworkManager },
            { ContributorRole.ResponsibleParty, UserRole.ResponsibleParty }
        };


        public List<UserRole> MapAndFilterRoles(List<ContributorRole>? rolesToMap)
        {
            return rolesToMap?
                .Select(role =>
                    RoleMapping.TryGetValue(role, out var mappedRole)
                    ? (UserRole?)mappedRole
                    : null
                )
                .Where(mappedRole => mappedRole.HasValue)
                .Select(mappedRole => mappedRole!.Value)
                .ToList()
                ?? new List<UserRole>();
        }
        public async Task AuditLogs(Invitation invitation, string userId, HeatNetwork heatNetwork)
        {
            // Log for Audit history
            var isRegistrationEnabledString = Environment.GetEnvironmentVariable("IS_REGISTRATION_ENABLED");
            if (!string.IsNullOrEmpty(isRegistrationEnabledString) &&
                    isRegistrationEnabledString.ToLower() == "true")

            {
                if (heatNetwork != null)
                {
                    var phase = heatNetwork.Phase;
                    var stage = HeatNetworkHelper.GetStageFromPhase(phase);
                    var invitedRole = invitation.InvitedRoles.FirstOrDefault();
                    var entryType = "";
                    switch (invitedRole)
                    {
                        case ContributorRole.DesignatedDutyHolder:
                            entryType = "Designated duty holder assigned";
                            break;
                        case ContributorRole.Contributor:
                            entryType = "Contributor assigned";
                            break;
                        default:
                            break;
                    }
                    await _auditService.SaveAuditAsync<HeatNetwork>(
                        entryType: entryType,
                        actorId: userId,
                        entityId: heatNetwork.HnId!,
                        oldState: heatNetwork,
                        newState: heatNetwork,
                        elementName: "NA",
                        phase: phase,
                        stage: stage
                    );
                }
            }
        }

        public async Task NotificationHistoryForAcceptingInvite(Invitation invitation, User user, HeatNetwork heatNetwork)
        {
            var invitedRole = invitation.InvitedRoles.FirstOrDefault();
            var eligibleRoles = new List<string>() { ContributorRole.ResponsibleParty.ToString() };
            var subject = string.Empty;
            var action = string.Empty;
            var description = string.Empty;
            var notificationType = NotificationHistoryType.NA;
            var actorIds = new List<string>() { invitation.InviterUserId };
            var heatNetworkName = heatNetwork != null ? heatNetwork.Name : "";

            if (invitedRole == ContributorRole.NetworkManager)
            {
                subject = NotificationHistorySubjects.HeatNetworkManagerJoined;
                action = NotificationHistoryActions.HeatNetworkManagers;
                description = $"{user.FirstName} {user.LastName} signed in";
                notificationType = NotificationHistoryType.NetworkManagerAcceptsInvite;
            }
            else if (invitedRole == ContributorRole.DesignatedDutyHolder)
            {
                // check if the invitor is Network Manager, if yes then add RP to actorIds
                var invitorDetailsOfNM = await _userService.GetUserWithDetailsAsync(invitation!.InviterUserId);
                if (invitorDetailsOfNM != null && invitorDetailsOfNM.InvitedRoles!.Contains(ContributorRole.NetworkManager))
                {
                    // Get the RP user details and add to actorIds
                    var invitaions = await GetByInvitedEmailAndOrgAsync(invitorDetailsOfNM.EmailId!, invitorDetailsOfNM.ActiveContributingOrgId!);
                    if (invitaions != null)
                        actorIds.AddRange(invitaions.InviterUserId);
                }

                eligibleRoles.Add(ContributorRole.NetworkManager.ToString());
                subject = NotificationHistorySubjects.DesignatedDutyHolderJoined;
                action = NotificationHistoryActions.DDHAndContributors;
                description = $"{user.FirstName} {user.LastName} joined {invitation.InvitedHnId}-{heatNetworkName}";
                notificationType = NotificationHistoryType.DdhAcceptsInviteToHeatNetwork;
            }
            else if (invitedRole == ContributorRole.Contributor)
            {
                await AddAssociatedNetworkManagerAndRpIds(invitation, actorIds);
                eligibleRoles.Add(ContributorRole.NetworkManager.ToString());
                eligibleRoles.Add(ContributorRole.DesignatedDutyHolder.ToString());
                subject = NotificationHistorySubjects.ContributorJoined;
                action = NotificationHistoryActions.DDHAndContributors;
                description = $"{user.FirstName} {user.LastName} joined {invitation.InvitedHnId}-{heatNetworkName}";
                notificationType = NotificationHistoryType.ContributorAcceptsInviteToHeatNetwork;
            }

            var notificationHistory = new NotificationHistory
            {
                NotificationType = notificationType,
                ActorsId = actorIds,
                Subject = subject,
                Description = description,
                Timestamp = DateTime.UtcNow,
                Action = action,
                EligibleRoles = eligibleRoles,
                HeatNetworkId = invitation.InvitedHnId,
                OrgId = invitation.InvitedOrgId,
                CreatedBy = user.Id
            };

            await _notificationHistoryService.CreateAsync(notificationHistory);
        }

        public async Task AddAssociatedNetworkManagerAndRpIds(Invitation invitation, List<string> actorIds)
        {
            var invitorDetails = await _userService.GetByIdAsync(invitation.InviterUserId);
            if (invitorDetails == null) return;

            var role = invitorDetails.HnRoleMappings
                .Where(mapping => mapping.HnId == invitation.InvitedHnId)
                .Select(mapping => mapping.Role)
                .FirstOrDefault();

            if (role == ContributorRole.NetworkManager)
            {
                var invitaions = await GetByInvitedEmailAndOrgAsync(invitorDetails.EmailId!, invitorDetails.ActiveContributingOrgId!);
                if (invitaions != null)
                    actorIds.AddRange(invitaions.InviterUserId);
            }
            else
            {
                var superInvitorDetails = await GetByInvitedDetailsAsync(
                    invitorDetails.EmailId,
                    invitorDetails.ActiveContributingOrgId!,
                    invitation.InvitedHnId!,
                    role);

                if (superInvitorDetails != null)
                {
                    actorIds.Add(superInvitorDetails.InviterUserId!);
                    // check if the invitor is Network Manager, if yes then add RP to actorIds
                    var invitorDetailsOfNM = await _userService.GetUserWithDetailsAsync(superInvitorDetails!.InviterUserId);
                    if (invitorDetailsOfNM != null && invitorDetailsOfNM.InvitedRoles!.Contains(ContributorRole.NetworkManager))
                    {
                        // Get the RP user details and add to actorIds
                        var invitaions = await GetByInvitedEmailAndOrgAsync(invitorDetailsOfNM.EmailId!, invitorDetailsOfNM.ActiveContributingOrgId!);
                        if (invitaions != null)
                            actorIds.AddRange(invitaions.InviterUserId);
                    }
                }
            }
        }

        public async Task<List<Invitation>> GetAcceptedInvitationsByInvitedEmail(string invitedEmail)
        {
            var acceptedInvitations = await _invitationsCollection
                .Find(invitation => invitation.InvitedEmail == invitedEmail && invitation.Status == InvitationStatus.Accepted)
                .ToListAsync();
            return acceptedInvitations;
        }

        public async Task<List<Invitation>> GetAcceptedInvitationsByInvitedEmailAndOrg(string invitedEmail, string invitedOrgId)
        {
            var acceptedInvitations = await _invitationsCollection
                .Find(invitation => invitation.InvitedEmail == invitedEmail && invitation.InvitedOrgId == invitedOrgId && invitation.Status == InvitationStatus.Accepted)
                .ToListAsync();
            return acceptedInvitations;
        }


        public async Task<PagedResult<GroupedUserResult>> GetGroupedUsersByOrganisationIdAsync(
            string organisationId,
            List<UserRole> roles,
            int pageNumber,
            int pageSize,
            string? sortBy = "name",
            string sortDirection = "asc")
        {
            if (pageNumber < 1)
            {
                pageNumber = 1;
            }

            if (pageSize < 1)
            {
                pageSize = 10;
            }

            if (roles == null || roles.Count == 0)
            {
                throw new ArgumentException(
                    "At least one user role must be provided.",
                    nameof(roles));
            }

            var roleNames = roles
                .Select(r => r.ToString())
                .ToList();

            var sortField = sortBy?.ToLowerInvariant() switch
            {
                "email" => "Email",
                "organisationname" => "WorkingOrgName",
                _ => "Name"
            };

            var sortOrder = string.Equals(
                sortDirection,
                "asc",
                StringComparison.OrdinalIgnoreCase) ? 1 : -1;

            // Match invitations by organisation and roles
            var matchStage = new BsonDocument("$match", new BsonDocument
            {
                { "invitedOrgId", organisationId },
                {
                    "invitedRoles",
                    new BsonDocument("$in", new BsonArray(roleNames))
                }
            });

            // Group invitations by person
            var groupStage = new BsonDocument("$group", new BsonDocument
            {
                {
                    "_id", new BsonDocument
                    {
                        { "firstName", "$firstName" },
                        { "lastName", "$lastName" },
                        { "email", "$invitedEmail" }
                    }
                },
                {
                    "UserId",
                    new BsonDocument("$first",
                        new BsonDocument("$toString", "$_id"))
                },
                {
                    "Name",
                    new BsonDocument("$first",
                        new BsonDocument("$concat", new BsonArray
                        {
                            new BsonDocument("$ifNull",
                                new BsonArray { "$firstName", "" }),
                            " ",
                            new BsonDocument("$ifNull",
                                new BsonArray { "$lastName", "" })
                        }))
                },
                {
                    "Email",
                    new BsonDocument("$first", "$invitedEmail")
                },
                {
                    "OrganisationId",
                    new BsonDocument("$first", "$invitedOrgId")
                },
                {
                    "WorkingOrgName",
                    new BsonDocument("$first", "$invitedOrgName")
                }
            });

            // Lookup organisation details for fallback name
            var lookupStage = new BsonDocument("$lookup", new BsonDocument
            {
                { "from", "organisations" },
                { "localField", "OrganisationId" },
                { "foreignField", "orgId" },
                { "as", "organisationDetails" }
            });

            // Use invited organisation name if available,
            // otherwise use the organisation name from lookup
            var addFieldsStage = new BsonDocument("$addFields", new BsonDocument
            {
                {
                    "WorkingOrgName",
                    new BsonDocument("$ifNull", new BsonArray
                    {
                        "$WorkingOrgName",
                        new BsonDocument("$arrayElemAt", new BsonArray
                        {
                            "$organisationDetails.name",
                            0
                        })
                    })
                }
            });

            // Project required fields
            var projectStage = new BsonDocument("$project", new BsonDocument
            {
                { "_id", 0 },
                { "UserId", 1 },
                { "Name", 1 },
                { "Email", 1 },
                { "OrganisationId", 1 },
                { "WorkingOrgName", 1 }
            });

            // Sort before pagination
            var sortStage = new BsonDocument("$sort", new BsonDocument
            {
                { sortField, sortOrder },
                { "UserId", 1 }
            });

            var skipStage = new BsonDocument(
                "$skip",
                (pageNumber - 1) * pageSize);

            var limitStage = new BsonDocument(
                "$limit",
                pageSize);

            var removeSortKeyStage = new BsonDocument("$unset", "SortKey");


            // Count query
            var countPipeline = new[]
            {
                matchStage,
                groupStage,
                new BsonDocument("$count", "count")
            };

            var countResult = await _invitationsCollection
                .Aggregate<BsonDocument>(countPipeline)
                .FirstOrDefaultAsync();

            var totalCount = countResult?
                .GetValue("count", 0)
                .ToInt32() ?? 0;

            // Data query
            var dataPipeline = new[]
            {
                matchStage,
                groupStage,
                lookupStage,
                addFieldsStage,
                projectStage,
                sortStage,
                skipStage,
                limitStage
            };

            var users = await _invitationsCollection
                .Aggregate<GroupedUserResult>(dataPipeline)
                .ToListAsync();

            return new PagedResult<GroupedUserResult>
            {
                Items = users,
                TotalCount = totalCount,
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalPages = (int)Math.Ceiling(
                    totalCount / (double)pageSize)
            };
        }
    }
}
