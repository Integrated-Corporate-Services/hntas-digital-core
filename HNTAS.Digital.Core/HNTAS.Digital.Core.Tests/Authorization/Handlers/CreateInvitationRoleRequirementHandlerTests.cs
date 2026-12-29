using HNTAS.Core.Api.Authorization;
using HNTAS.Core.Api.Authorization.Handlers;
using HNTAS.Core.Api.Authorization.Helpers;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System.Text.Json;

namespace HNTAS.Core.Api.Tests.Authorization.Handlers;

public class CreateInvitationRoleRequirementHandlerTests
{
    private const string OrgId = "ORG001";
    private const string OtherOrgId = "ORG002";
    private const string HnId = "HN001";
    private const string OtherHnId = "HN002";

    private readonly CreateInvitationRoleRequirementHandler _handler = new();

    [Theory]
    [InlineData(UserRole.ResponsibleParty, ContributorRole.NetworkManager)]
    [InlineData(UserRole.ResponsibleParty, ContributorRole.DesignatedDutyHolder)]
    [InlineData(UserRole.ResponsibleParty, ContributorRole.Contributor)]
    [InlineData(UserRole.NetworkManager, ContributorRole.DesignatedDutyHolder)]
    [InlineData(UserRole.NetworkManager, ContributorRole.Contributor)]
    [InlineData(UserRole.DesignatedDutyHolder, ContributorRole.Contributor)]
    public async Task HandleAsync_ShouldAllowValidInvitations(
        UserRole inviterRole,
        ContributorRole invitedRole)
    {
        var hnId = invitedRole == ContributorRole.NetworkManager
            ? null
            : HnId;

        var principal = CreatePrincipal(
            inviterRole,
            OrgId,
            inviterRole == UserRole.DesignatedDutyHolder ? HnId : null);

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            hnId,
            invitedRole);

        Assert.True(result);
    }

    [Theory]
    [InlineData(UserRole.NetworkManager, ContributorRole.NetworkManager)]
    [InlineData(UserRole.DesignatedDutyHolder, ContributorRole.NetworkManager)]
    [InlineData(UserRole.DesignatedDutyHolder, ContributorRole.DesignatedDutyHolder)]
    [InlineData(UserRole.Contributor, ContributorRole.NetworkManager)]
    [InlineData(UserRole.Contributor, ContributorRole.DesignatedDutyHolder)]
    [InlineData(UserRole.Contributor, ContributorRole.Contributor)]
    public async Task HandleAsync_ShouldDenyInvalidInvitations(
        UserRole inviterRole,
        ContributorRole invitedRole)
    {
        var principal = CreatePrincipal(
            inviterRole,
            OrgId,
            inviterRole is UserRole.DesignatedDutyHolder or UserRole.Contributor
                ? HnId
                : null);

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            HnId,
            invitedRole);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowRpInvitingNmWithoutHnId()
    {
        var principal = CreatePrincipal(
            UserRole.ResponsibleParty,
            OrgId,
            null);

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            null,
            ContributorRole.NetworkManager);

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyDifferentOrganisation()
    {
        var principal = CreatePrincipal(
            UserRole.ResponsibleParty,
            OrgId,
            null);

        var result = await AuthorizeAsync(
            principal,
            OtherOrgId,
            null,
            ContributorRole.NetworkManager);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyDdhInvitingContributorForDifferentHeatNetwork()
    {
        var principal = CreatePrincipal(
            UserRole.DesignatedDutyHolder,
            OrgId,
            HnId);

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            OtherHnId,
            ContributorRole.Contributor);

        Assert.False(result);
    }

    [Theory]
    [InlineData(UserRole.ResponsibleParty, ContributorRole.DesignatedDutyHolder)]
    [InlineData(UserRole.ResponsibleParty, ContributorRole.Contributor)]
    [InlineData(UserRole.NetworkManager, ContributorRole.DesignatedDutyHolder)]
    [InlineData(UserRole.NetworkManager, ContributorRole.Contributor)]
    [InlineData(UserRole.DesignatedDutyHolder, ContributorRole.Contributor)]
    public async Task HandleAsync_ShouldDenyHeatNetworkInvitationsWithoutHnId(
        UserRole inviterRole,
        ContributorRole invitedRole)
    {
        var principal = CreatePrincipal(
            inviterRole,
            OrgId,
            inviterRole == UserRole.DesignatedDutyHolder ? HnId : null);

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            null,
            invitedRole);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyEmptyInvitedRoles()
    {
        var principal = CreatePrincipal(
            UserRole.ResponsibleParty,
            OrgId,
            null);

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            HnId);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyMissingOrganisation()
    {
        var principal = CreatePrincipal(
            UserRole.ResponsibleParty,
            OrgId,
            null);

        var result = await AuthorizeAsync(
            principal,
            null,
            null,
            ContributorRole.NetworkManager);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowLegacyUser()
    {
        var principal = CreateLegacyPrincipal();

        var result = await AuthorizeAsync(
            principal,
            OrgId,
            HnId,
            ContributorRole.Contributor);

        Assert.True(result);
    }

    private async Task<bool> AuthorizeAsync(
        ClaimsPrincipal principal,
        string? orgId,
        string? hnId,
        params ContributorRole[] invitedRoles)
    {
        var requirement = new Api.Authorization.Requirements.CreateInvitationRoleRequirement();

        var resource = new InvitationAuthorizationResource(
            orgId!,
            hnId,
            invitedRoles.ToList());

        var context = new AuthorizationHandlerContext(
            new IAuthorizationRequirement[] { requirement },
            principal,
            resource);

        await _handler.HandleAsync(context);

        return context.HasSucceeded;
    }

    private static ClaimsPrincipal CreatePrincipal(
         UserRole role,
         string orgId,
         string? hnId)
    {
        var claims = new List<Claim>
        {
            new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.RoleMappings),
            new Claim(
                SecurityConstants.Claims.RoleMapping,
                JsonSerializer.Serialize(new
                {
                    OrgId = orgId,
                    HnId = hnId,
                    Role = role.ToString()
                }))
        };

        var identity = new ClaimsIdentity(
            claims,
            authenticationType: "Test");

        return new ClaimsPrincipal(identity);
    }

    private static ClaimsPrincipal CreateLegacyPrincipal()
    {
        var claims = new List<Claim>
        {
            new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.Legacy)
        };

        var identity = new ClaimsIdentity(
            claims,
            authenticationType: "Test");

        return new ClaimsPrincipal(identity);
    }
}