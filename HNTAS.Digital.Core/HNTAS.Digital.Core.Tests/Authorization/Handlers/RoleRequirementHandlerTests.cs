using System.Security.Claims;
using System.Text.Json;
using HNTAS.Core.Api.Authorization;
using HNTAS.Core.Api.Authorization.Handlers;
using HNTAS.Core.Api.Authorization.Requirements;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace HNTAS.Core.Api.Tests.Authorization.Handlers;

public class RoleRequirementHandlerTests
{
    private readonly RoleRequirementHandler _handler = new();

    private const string OrgId = "ORG001";
    private const string HnId = "HN001";

    [Theory]
    [InlineData(UserRole.ResponsibleParty)]
    [InlineData(UserRole.NetworkManager)]
    [InlineData(UserRole.DesignatedDutyHolder)]
    [InlineData(UserRole.Contributor)]
    public async Task HandleAsync_ShouldAllowUserWithMatchingRole(
        UserRole role)
    {
        var principal = CreatePrincipal(role.ToString());

        var result = await AuthorizeAsync(
            principal,
            role);

        Assert.True(result);
    }

    [Theory]
    [InlineData(UserRole.ResponsibleParty, UserRole.NetworkManager)]
    [InlineData(UserRole.NetworkManager, UserRole.DesignatedDutyHolder)]
    [InlineData(UserRole.DesignatedDutyHolder, UserRole.Contributor)]
    [InlineData(UserRole.Contributor, UserRole.ResponsibleParty)]
    public async Task HandleAsync_ShouldDenyUserWithoutMatchingRole(
        UserRole userRole,
        UserRole allowedRole)
    {
        var principal = CreatePrincipal(userRole.ToString());

        var result = await AuthorizeAsync(
            principal,
            allowedRole);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowWhenOneOfMultipleRolesMatches()
    {
        var principal = CreatePrincipal(
            UserRole.NetworkManager.ToString(),
            UserRole.DesignatedDutyHolder.ToString());

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty,
            UserRole.DesignatedDutyHolder);

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenNoneOfMultipleRolesMatch()
    {
        var principal = CreatePrincipal(
            UserRole.DesignatedDutyHolder.ToString(),
            UserRole.Contributor.ToString());

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty,
            UserRole.NetworkManager);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowRegistrationPolicyWithNoAllowedRoles()
    {
        var principal = CreatePrincipal();

        var result = await AuthorizeAsync(principal);

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenRoleMappingsAreEmptyAndRoleIsRequired()
    {
        var principal = CreatePrincipal();

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowLegacyUser()
    {
        var principal = CreateLegacyPrincipal();

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty);

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowLegacyUserEvenWithoutMatchingRole()
    {
        var principal = CreateLegacyPrincipal();

        var result = await AuthorizeAsync(
            principal,
            UserRole.NetworkManager);

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenAuthorizationModelClaimIsMissing()
    {
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(authenticationType: "Test"));

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyUnknownRole()
    {
        var principal = CreatePrincipal("UnknownRole");

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty);

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowCaseInsensitiveRole()
    {
        var principal = CreatePrincipal("responsibleparty");

        var result = await AuthorizeAsync(
            principal,
            UserRole.ResponsibleParty);

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenOnlyInvalidRolesExist()
    {
        var principal = CreatePrincipal(
            "InvalidRole",
            "AnotherInvalidRole");

        var result = await AuthorizeAsync(
            principal,
            UserRole.NetworkManager);

        Assert.False(result);
    }

    private async Task<bool> AuthorizeAsync(
        ClaimsPrincipal principal,
        params UserRole[] allowedRoles)
    {
        var requirement = new RoleRequirement(allowedRoles);

        var context = new AuthorizationHandlerContext(
            new IAuthorizationRequirement[] { requirement },
            principal,
            resource: null);

        await _handler.HandleAsync(context);

        return context.HasSucceeded;
    }

    private static ClaimsPrincipal CreatePrincipal(
        params string[] roles)
    {
        var claims = new List<Claim>
        {
            new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.RoleMappings)
        };

        foreach (var role in roles)
        {
            claims.Add(new Claim(
                SecurityConstants.Claims.RoleMapping,
                JsonSerializer.Serialize(new
                {
                    OrgId,
                    HnId = role is nameof(UserRole.ResponsibleParty)
                        or nameof(UserRole.NetworkManager)
                        ? null
                        : HnId,
                    Role = role
                })));
        }

        return new ClaimsPrincipal(
            new ClaimsIdentity(claims, "Test"));
    }

    private static ClaimsPrincipal CreateLegacyPrincipal()
    {
        return new ClaimsPrincipal(
            new ClaimsIdentity(
                new[]
                {
                    new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.Legacy)
                },
                "Test"));
    }
}