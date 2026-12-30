using AutoMapper;
using HNTAS.Core.Api.Authorization;
using HNTAS.Core.Api.Authorization.Helpers;
using HNTAS.Core.Api.Data.Models;
using HNTAS.Core.Api.Enums;
using HNTAS.Core.Api.Extensions;
using HNTAS.Core.Api.Helpers;
using HNTAS.Core.Api.Interfaces;
using HNTAS.Core.Api.Models;
using HNTAS.Core.Api.Models.Contributor;
using HNTAS.Core.Api.Models.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Net.Mime;
using System.Security.Claims;

namespace HNTAS.Core.Api.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class InvitationsController : ControllerBase
    {
        private readonly IUserService _userService;
        private readonly IInvitationService _invitationService;
        private readonly ILogger<InvitationsController> _logger;
        private readonly IConfiguration _configuration;
        private readonly IEmailService _emailService;
        private readonly IHeatNetworkService _hnService;
        private readonly IOrganisationService _organisationService;
        private readonly INotificationHistoryService _notificationHistoryService;
        private readonly IMapper _mapper;
        private readonly IAuthorizationService _authorizationService;


        public InvitationsController(
            IUserService userService,
            IInvitationService invitationService,
            ILogger<InvitationsController> logger,
            IConfiguration configuration,
            IEmailService emailService,
            IHeatNetworkService hnService,
            IMapper mapper,
            IOrganisationService organisationService,
            INotificationHistoryService notificationHistoryService,
            IAuthorizationService authorizationService)
        {
            _userService = userService;
            _invitationService = invitationService;
            _logger = logger;
            _configuration = configuration;
            _emailService = emailService;
            _hnService = hnService;
            _mapper = mapper;
            _organisationService = organisationService;
            _notificationHistoryService = notificationHistoryService;
            _authorizationService = authorizationService;
        }

        /// <summary>
        /// Retrieves a specific invitation by its ID.
        /// </summary>
        /// <param name="id">The unique identifier of the invitation.</param>
        /// <returns>
        /// 200 OK with the invitation details if found;  
        /// 404 Not Found if no invitation exists with the given ID.
        /// </returns>
        [AllowAnonymous]
        [HttpGet("{id:length(24)}")]
        [ProducesResponseType(typeof(InvitedUserResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<InvitedUserResponse>> GetInvitationById(string id)
        {
            var invitation = await _invitationService.GetByIdAsync(id);
            if (invitation == null)
            {
                _logger.LogInformation("Invitation not found for the invitationId: {InvitationId}", id.ToSafeLog());
                return NotFound();
            }

            var response = _mapper.Map<InvitedUserResponse>(invitation);
            return Ok(response);
        }



        /// <summary>
        /// Updates New User Invitation in the User object
        /// </summary>
        /// <param name="request"></param>
        /// <returns>204 when the update is successful</returns>
        [HttpPost("add-user-invitation")]
        [Consumes(MediaTypeNames.Application.Json)]
        [ProducesResponseType(typeof(string), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult> AddUserInvitation([FromBody] AddInvitationRequest request)
        {
            //get the userId from the claims
            var userId = User.FindFirstValue(SecurityConstants.Claims.UserId);

            if (!ModelState.IsValid)
            {
                _logger.LogWarning("Invalid invitation data for user ID: {UserId}. Errors: {Errors}",
                    userId.ToSafeLog(), string.Join("; ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
                return ValidationProblem(ModelState);
            }

            var resource = new InvitationAuthorizationResource(
                OrgId: request.OrgId,
                HnId: request.HnId,
                InvitedRoles: request.ContributorRoles);

            var authResult = await _authorizationService.AuthorizeAsync(
                User,
                resource,
                SecurityConstants.Policies.CanAddInvitation);

            if (!authResult.Succeeded)
                return Forbid();

            try
            {

                var hnDetails = null as HeatNetwork;
                //check if HnId exists in the system
                if (request.HnId != null)
                {
                    hnDetails = await _hnService.GetByHnIdAsync(request.HnId);
                    if (hnDetails == null)
                    {
                        _logger.LogWarning("Heat Network with HnId {HnId} not found for invitation.", request.HnId.ToSafeLog());
                        return NotFound(new ProblemDetails
                        {
                            Status = StatusCodes.Status404NotFound,
                            Title = "Heat Network Not Found",
                            Detail = $"No heat network found with the provided HnId ({request.HnId})."
                        });
                    }
                }

                var existingUser = await _userService.GetUserWithDetailsAsync(userId);
                if (existingUser == null)
                {
                    _logger.LogWarning("User with ID {UserId} not found for invitation update.", userId.ToSafeLog());
                    return NotFound();
                }

                //var invitedOrgId = existingUser.Roles.Contains(UserRole.ResponsibleParty) ? existingUser.OrgId : existingUser.ActiveContributingOrgId;
                // Create a new Invitation document and save it to the new collection
                var newInvitation = new Invitation
                {
                    FirstName = request.FirstName,
                    LastName = request.LastName,
                    InviterUserId = existingUser.Id, // Link to the user who sent the invite
                    InvitedEmail = request.EmailAddress.ToLower(),
                    InvitedHnId = request.HnId,
                    InvitedOrgId = request.OrgId,
                    InvitedRoles = request.ContributorRoles,
                    Status = InvitationStatus.Invited, // Status should be 'Invited' for a new invitation
                    InvitedAt = DateTime.UtcNow,
                    RolesToReplace = request.RolesToReplace,
                    ReplacedUserId = request.ReplacedUserId,
                    JobTitle = request.JobTitle,
                    InvitedOrgName = request.InvitedOrgName
                };

                await _invitationService.CreateAsync(newInvitation); // Save the invitation to its collection

                _logger.LogInformation("Invitation sent by user {UserId}. New invitation ID: {InvitationId}", userId.ToSafeLog(), newInvitation.Id);


                if (request.ReplacedUserId != null && !(request.RolesToReplace.Contains(ContributorRole.ResponsibleParty)
                    || request.RolesToReplace.Contains(ContributorRole.NetworkManager)))
                {
                    var userToUpdate = await _userService.GetByIdAsync(request.ReplacedUserId);
                    if (userToUpdate != null)
                    {
                        var rolesToRemove = request.RolesToReplace.ToHashSet();
                        userToUpdate.HnRoleMappings = userToUpdate.HnRoleMappings
                                                        .Where(mapping =>
                                                            mapping.HnId != request.HnId ||
                                                            !rolesToRemove.Contains(mapping.Role))
                                                        .ToList();

                        await _userService.UpdateAsync(userToUpdate.Id, userToUpdate);

                        //send an email to existing user that his heat network is discontinued
                        await _emailService.TrySendHNDiscontinedEmailAsync(userToUpdate, hnDetails?.Name, request.ContributorRoles.FirstOrDefault());
                    }
                }

                await NotificationHistoryForAddInvite(existingUser, newInvitation);

                return StatusCode(StatusCodes.Status201Created, newInvitation.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while creating an invitation for user with ID: {UserId}", userId.ToSafeLog());
                return StatusCode(StatusCodes.Status500InternalServerError, "An unexpected error occurred while creating the invitation.");
            }
        }

        /// <summary>
        /// Sends an invitation email for a specific invitation ID using the provided token.
        /// </summary>
        /// <param name="invitationId">The ID of the invitation to send.</param>
        /// <param name="token">The token used to personalize and secure the invitation link.</param>
        /// <returns>204 No Content if the email was sent successfully; 404 if the invitation or heat network is not found; 500 for unexpected errors.</returns>
        [HttpPost("{invitationId}/send-email")]
        [Consumes(MediaTypeNames.Application.Json)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SendInvitationEmail(string invitationId, [FromBody] SendInvitationEmailRequest request)
        {
            var invitation = await _invitationService.GetByIdAsync(invitationId);

            if (invitation == null || invitation.Status != InvitationStatus.Invited)
            {
                _logger.LogInformation("Invitation not found for the invitationId : {InvitationId}", invitationId.ToSafeLog());
                return NotFound();
            }

            if (invitation?.InvitedHnId != null)
            {
                var hn = await _hnService.GetByHnIdAsync(invitation.InvitedHnId);
                var inviterUser = await _userService.GetByIdAsync(invitation.InviterUserId);
                var organisation = await _organisationService.GetByOrgIdAsync(inviterUser.OrgId ?? inviterUser.ActiveContributingOrgId);
                await _emailService.TrySendHeatNetworkInvitationEmailAsync(invitation, request.Token, hn?.Name!, organisation.Name);
            }
            else if (invitation?.InvitedOrgId != null)
            {
                var inviterUser = await _userService.GetByIdAsync(invitation.InviterUserId);
                var userResponse = _mapper.Map<UserResponse>(inviterUser);
                var organisation = await _organisationService.GetByOrgIdAsync(invitation?.InvitedOrgId);
                await _emailService.TrySendOrganisationInvitationEmailAsync(invitation, request.Token, organisation.Name, userResponse?.FullName);
            }

            _logger.LogInformation("Invitation email sent for ID: {InvitationId}", invitationId.ToSafeLog());

            return NoContent();
        }

        [AllowAnonymous]
        [HttpPatch("accept-invitation")]
        [Consumes(MediaTypeNames.Application.Json)]
        [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(string), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [Produces("application/json")]
        public async Task<IActionResult> AcceptInvitation(InvitedUserRequest request)
        {
            var result = await _invitationService.AcceptAsync(request);

            if (result.IsNotFound)
                return NotFound();

            //send an email to the inviter that the invitation is accepted
            //get inviter user details
            var invitation = await _invitationService.GetByIdAsync(request.InvitationId);
            
            if(invitation?.InvitedRoles != null && invitation.InvitedRoles.Contains(ContributorRole.NetworkManager))
            {
                var inviterUser = await _userService.GetByIdAsync(invitation.InviterUserId);
                var inviter_full_name = $"{StringFormatter.ToTitleCaseSingleWord(inviterUser.FirstName)} {StringFormatter.ToTitleCaseSingleWord(inviterUser.LastName)}".Trim();
                var invitedOrg = await _organisationService.GetByOrgIdAsync(invitation.InvitedOrgId);

                await _emailService.TrySendNetworkManagerAcceptedToRPEmailAsync(invitation, inviter_full_name, inviterUser.EmailId, invitedOrg.Name);
            }


            return result.IsCreated
                ? StatusCode(201, result.UserId)
                : Ok(result.UserId);
        }

        /// <summary>
        /// Rejects a pending invitation by ID.
        /// </summary>
        /// <param name="invitationId">The ID of the invitation to reject.</param>
        /// <returns>204 No Content if successful; 404 if not found; 400 if already accepted or rejected.</returns>
        [AllowAnonymous]
        [HttpPost("{invitationId}/Reject")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> RejectInvitation(string invitationId)
        {
            var invitation = await _invitationService.GetByIdAsync(invitationId);
            if (invitation == null)
            {
                _logger.LogWarning("Invitation not found for ID: {InvitationId}", invitationId.ToSafeLog());
                return NotFound();
            }

            if (invitation.Status != InvitationStatus.Invited)
            {
                return BadRequest("Only pending invitations can be rejected.");
            }

            invitation.Status = InvitationStatus.Rejected;
            invitation.RejectedAt = DateTime.UtcNow;

            await _invitationService.UpdateAsync(invitationId, invitation);
            await NotificationHistoryForRejectInvite(invitation);

            //get inviter user details
            var inviterUser = await _userService.GetByIdAsync(invitation.InviterUserId);
            var inviter_full_name = $"{StringFormatter.ToTitleCaseSingleWord(inviterUser.FirstName)} {StringFormatter.ToTitleCaseSingleWord(inviterUser.LastName)}".Trim();

            //find invited organisation name
            string invited_org_name = string.Empty;
            if(invitation.InvitedOrgId != null)
            {
                var invitedOrg = await _organisationService.GetByOrgIdAsync(invitation.InvitedOrgId);
                invited_org_name = invitedOrg?.Name ?? string.Empty;
            }
            else
            {
                var invitedOrg = await _organisationService.GetOrganisationByHnId(invitation.InvitedHnId);
                invited_org_name = invitedOrg?.Name ?? string.Empty;
            }

            await _emailService.TrySendRejectionInvitationEmailAsync(invitation, inviter_full_name, inviterUser.EmailId, invited_org_name);

            _logger.LogInformation("Invitation {InvitationId} was rejected and email sent.", invitationId.ToSafeLog());
            return NoContent();
        }


        /// <summary>
        /// Retrieves a list of invitations by invitedEmail and invitedOrgId.
        /// </summary>        
        /// <returns>
        /// 200 OK with the invitations list if found;  
        /// 404 Not Found if no invitation exists with the given invitedEmail and invitedOrgId.
        /// </returns>
        [AllowAnonymous]
        [HttpGet("user-invitations")]
        [ProducesResponseType(typeof(List<Invitation>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]        
        public async Task<ActionResult<List<Invitation>>> GetInvitationByEmailAndOrg(string invitedEmail, string invitedOrgId)
        {
            var invitation = await _invitationService.GetAcceptedInvitationsByInvitedEmailAndOrg(invitedEmail, invitedOrgId);
            if (invitation == null || !invitation.Any())
            {
                _logger.LogInformation("Invitation not found for the invitedOrgId: {InvitedOrgId}", invitedOrgId.ToSafeLog());
                return NotFound();
            }            
            return Ok(invitation);
        }

        [HttpGet("organisations/{organisationId}/users")]
        [ProducesResponseType(typeof(PagedResult<GroupedUserResult>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetGroupedUsersByOrganisationId(
          string organisationId,
          [FromQuery(Name = "roles")] string[] roles,
          [FromQuery] int pageNumber = 1,
          [FromQuery] int pageSize = 20,
          [FromQuery] string sortBy = "name",
          [FromQuery] string sortDirection = "asc")
        {
            if (roles == null || roles.Length == 0)
            {
                return BadRequest("At least one user role must be provided.");
            }

            var parsedRoles = new List<UserRole>();

            foreach (var role in roles.SelectMany(r => r.Split(',', StringSplitOptions.TrimEntries)))
            {
                if (string.IsNullOrWhiteSpace(role) ||
                    !Enum.TryParse<UserRole>(role, true, out var parsedRole) ||
                    !Enum.IsDefined(typeof(UserRole), parsedRole))
                {
                    return BadRequest($"Invalid user role: {role}");
                }

                if (!parsedRoles.Contains(parsedRole))
                {
                    parsedRoles.Add(parsedRole);
                }
            }

            var result = await _invitationService.GetGroupedUsersByOrganisationIdAsync(
                organisationId,
                parsedRoles,
                pageNumber,
                pageSize,
                sortBy,
                sortDirection);

            return Ok(result);
        }

        private async Task NotificationHistoryForAddInvite(UserDetailsResult user, Invitation invitation)
        {
            var subject = string.Empty;
            var description = string.Empty;
            ContributorRole inviterRole;
            if (user.Roles.Contains(UserRole.ResponsibleParty))
            {
                inviterRole = ContributorRole.ResponsibleParty;
            }
            else
            {
                inviterRole = user.InvitedRoles!.FirstOrDefault();
            }

            var date = DateTime.UtcNow;
            var action = string.Empty;
            var heatNetworkId = invitation.InvitedHnId;
            var eligibleRoles = new List<string>();
            NotificationHistoryType notificationType = NotificationHistoryType.NA;
            var invitedRole = invitation.InvitedRoles.FirstOrDefault();
            var invitedPerson = $"{invitation.FirstName} {invitation.LastName}".Trim();
            description = $"Email to {invitedPerson}";
            var actorIds = new List<string> { invitation.InviterUserId };
            if (inviterRole == ContributorRole.ResponsibleParty)
            {
                eligibleRoles = new List<string>
                {
                    ContributorRole.ResponsibleParty.ToString(),
                };

                if (invitedRole == ContributorRole.DesignatedDutyHolder)
                {
                    subject = NotificationHistorySubjects.DesignatedDutyHolderInvited;
                    notificationType = NotificationHistoryType.RpInvitesDdhToHeatNetwork;
                }
                else if (invitedRole == ContributorRole.NetworkManager)
                {
                    subject = NotificationHistorySubjects.HeatNetworkManagerInvited;
                    notificationType = NotificationHistoryType.RpInvitesNetworkManager;
                }
                else if (invitedRole == ContributorRole.Contributor)
                {
                    notificationType = NotificationHistoryType.RpInvitesContributorToHeatNetwork;
                    subject = NotificationHistorySubjects.ContributorInvited;
                }
            }
            else if (inviterRole == ContributorRole.NetworkManager) // Network Manager
            {
                // Add the Responsible Party as an actor for the notification
                var nmInvitation = await _invitationService.GetByInvitedEmailAndOrgAsync(user.EmailId, user.ActiveContributingOrgId!);
                var rpId = nmInvitation?.InviterUserId;
                if (rpId != null && !actorIds.Contains(rpId))
                {
                    actorIds.Add(rpId);
                }
                eligibleRoles = new List<string>
                {
                    ContributorRole.ResponsibleParty.ToString(),
                    ContributorRole.NetworkManager.ToString()
                };

                if (invitedRole == ContributorRole.DesignatedDutyHolder)
                {
                    notificationType = NotificationHistoryType.NetworkManagerInvitesDdhToHeatNetwork;
                    subject = NotificationHistorySubjects.DesignatedDutyHolderInvited;
                }
                else if (invitedRole == ContributorRole.Contributor)
                {
                    notificationType = NotificationHistoryType.NetworkManagerInvitesContributorToHeatNetwork;
                    subject = NotificationHistorySubjects.ContributorInvited;
                }
            }
            else if (inviterRole == ContributorRole.DesignatedDutyHolder)
            {
                await AddAssociatedNetworkManagerAndRpIds(invitation, actorIds);

                eligibleRoles = new List<string>
                {
                    ContributorRole.ResponsibleParty.ToString(),
                    ContributorRole.NetworkManager.ToString(),
                };
                notificationType = NotificationHistoryType.DdhInvitesContributorToHeatNetwork;

                if (invitedRole == ContributorRole.Contributor)
                {
                    eligibleRoles.Add(ContributorRole.Contributor.ToString());
                    subject = NotificationHistorySubjects.ContributorInvited;
                }
            }

            var notificationHistory = new NotificationHistory
            {
                NotificationType = notificationType,
                ActorsId = actorIds,
                Subject = subject,
                Description = description,
                Timestamp = date,
                Action = action,
                OrgId = invitation.InvitedOrgId,
                HeatNetworkId = heatNetworkId,
                CreatedBy = invitation.InviterUserId,
                EligibleRoles = eligibleRoles
            };
            await _notificationHistoryService.CreateAsync(notificationHistory);
        }

        private async Task NotificationHistoryForRejectInvite(Invitation invitation)
        {
            var subject = string.Empty;
            var description = string.Empty;
            var date = DateTime.UtcNow;
            var action = string.Empty;
            var heatNetworkId = invitation.InvitedHnId;
            var eligibleRoles = new List<string> { ContributorRole.ResponsibleParty.ToString() };
            NotificationHistoryType notificationType = NotificationHistoryType.NA;
            var invitedRole = invitation.InvitedRoles.FirstOrDefault();
            var invitedPerson = $"{invitation.FirstName} {invitation.LastName}".Trim();
            description = $"{invitation.FirstName} {invitation.LastName} rejected, please take alternate action";
            var actorIds = new List<string>() { invitation.InviterUserId };

            if (invitedRole == ContributorRole.DesignatedDutyHolder)
            {
                // check if the invitor is Network Manager, if yes then add RP to actorIds
                var invitorDetailsOfNM = await _userService.GetUserWithDetailsAsync(invitation!.InviterUserId);
                if (invitorDetailsOfNM != null && invitorDetailsOfNM.InvitedRoles!.Contains(ContributorRole.NetworkManager))
                {
                    // Get the RP user details and add to actorIds
                    var invitaions = await _invitationService.GetByInvitedEmailAndOrgAsync(invitorDetailsOfNM.EmailId!, invitorDetailsOfNM.ActiveContributingOrgId!);
                    if (invitaions != null)
                        actorIds.AddRange(invitaions.InviterUserId);
                }
                eligibleRoles.Add(ContributorRole.NetworkManager.ToString());
                subject = NotificationHistorySubjects.DesignatedDutyHolderRejected;
                notificationType = NotificationHistoryType.DdhRejectsInviteToHeatNetwork;
                action = NotificationHistoryActions.DDHAndContributors;
            }
            else if (invitedRole == ContributorRole.Contributor)
            {
                await AddAssociatedNetworkManagerAndRpIds(invitation, actorIds);
                eligibleRoles.Add(ContributorRole.NetworkManager.ToString());
                subject = NotificationHistorySubjects.ContributorRejected;
                notificationType = NotificationHistoryType.ContributorRejectsInviteToHeatNetwork;
                action = NotificationHistoryActions.DDHAndContributors;
            }
            else if (invitedRole == ContributorRole.NetworkManager)
            {
                subject = NotificationHistorySubjects.HeatNetworkManagerRejected;
                notificationType = NotificationHistoryType.NetworkManagerRejectsInvite;
                action = NotificationHistoryActions.HeatNetworkManagers;
            }

            var notificationHistory = new NotificationHistory
            {
                NotificationType = notificationType,
                ActorsId = actorIds,
                Subject = subject,
                Description = description,
                Timestamp = date,
                Action = action,
                OrgId = invitation.InvitedOrgId,
                HeatNetworkId = heatNetworkId,
                CreatedBy = invitation.InviterUserId,
                EligibleRoles = eligibleRoles
            };
            await _notificationHistoryService.CreateAsync(notificationHistory);
        }

        private async Task AddAssociatedNetworkManagerAndRpIds(Invitation invitation, List<string> actorIds)
        {
            var invitorDetails = await _userService.GetByIdAsync(invitation.InviterUserId);
            if (invitorDetails == null) return;

            var role = invitorDetails.HnRoleMappings
                .Where(mapping => mapping.HnId == invitation.InvitedHnId)
                .Select(mapping => mapping.Role)
                .FirstOrDefault();

            if (role == ContributorRole.NetworkManager)
            {
                var invitaions = await _invitationService.GetByInvitedEmailAndOrgAsync(invitorDetails.EmailId!, invitorDetails.ActiveContributingOrgId!);
                if (invitaions != null)
                    actorIds.AddRange(invitaions.InviterUserId);
            }
            else
            {
                var superInvitorDetails = await _invitationService.GetByInvitedDetailsAsync(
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
                        var invitaions = await _invitationService.GetByInvitedEmailAndOrgAsync(invitorDetailsOfNM.EmailId!, invitorDetailsOfNM.ActiveContributingOrgId!);
                        if (invitaions != null)
                            actorIds.AddRange(invitaions.InviterUserId);
                    }
                }
            }
        }
    }
}