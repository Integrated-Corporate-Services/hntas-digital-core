using System.Security.Claims;
using System.Text.Json;
using HNTAS.Core.Api.Authorization;
using HNTAS.Core.Api.Authorization.Handlers;
using HNTAS.Core.Api.Authorization.Requirements;
using HNTAS.Core.Api.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace HNTAS.Core.Api.Tests.Authorization.Handlers;

public class HeatNetworkRequirementHandlerTests
{
    private const string OrgId = "ORG001";
    private const string OtherOrgId = "ORG002";
    private const string HnId = "HN001";

    [Theory]
    [InlineData(UserRole.ResponsibleParty)]
    [InlineData(UserRole.NetworkManager)]
    public async Task HandleAsync_ShouldAllowUserWithMatchingRoleAndOrganisation(
        UserRole role)
    {
        var principal = CreatePrincipal((role, OrgId, null));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: new[]
            {
                UserRole.ResponsibleParty,
                UserRole.NetworkManager
            });

        Assert.True(result);
    }

    [Theory]
    [InlineData(UserRole.DesignatedDutyHolder)]
    [InlineData(UserRole.Contributor)]
    public async Task HandleAsync_ShouldDenyUserWithoutAllowedRole(
        UserRole role)
    {
        var principal = CreatePrincipal((role, OrgId, HnId));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: new[]
            {
                UserRole.ResponsibleParty,
                UserRole.NetworkManager
            });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenRoleAndOrganisationAreInDifferentMappings()
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null),
            (UserRole.Contributor, OtherOrgId, HnId));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OtherOrgId,
            allowedRoles: new[]
            {
                UserRole.ResponsibleParty,
                UserRole.NetworkManager
            });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowWhenOneMappingMatchesBothRoleAndOrganisation()
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null),
            (UserRole.Contributor, OtherOrgId, HnId));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: new[]
            {
                UserRole.ResponsibleParty,
                UserRole.NetworkManager
            });

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyDifferentOrganisation()
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OtherOrgId,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowOrganisationIdRouteParameter()
    {
        var principal = CreatePrincipal(
            (UserRole.ResponsibleParty, OrgId, null));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            routeKey: "organisationId",
            allowedRoles: new[] { UserRole.ResponsibleParty });

        Assert.True(result);
    }

    [Theory]
    [InlineData("orgId")]
    [InlineData("organisationId")]
    public async Task HandleAsync_ShouldAllowOrganisationQueryParameter(
        string queryKey)
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null));

        var result = await AuthorizeAsync(
            principal,
            queryOrgId: OrgId,
            queryKey: queryKey,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.True(result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task HandleAsync_ShouldDenyMissingOrEmptyOrganisationId(
        string? orgId)
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: orgId,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenNoMappingsMatch()
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null),
            (UserRole.Contributor, OtherOrgId, HnId));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: "ORG003",
            allowedRoles: new[]
            {
                UserRole.ResponsibleParty,
                UserRole.NetworkManager
            });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenRoleMappingsAreEmpty()
    {
        var principal = CreatePrincipal();

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowLegacyUser()
    {
        var principal = CreateLegacyPrincipal();

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldAllowLegacyUserWithoutOrganisationId()
    {
        var principal = CreateLegacyPrincipal();

        var result = await AuthorizeAsync(
            principal,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.True(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenAuthorizationModelIsMissing()
    {
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(authenticationType: "Test"));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: new[] { UserRole.NetworkManager });

        Assert.False(result);
    }

    [Fact]
    public async Task HandleAsync_ShouldDenyWhenAllowedRolesAreEmpty()
    {
        var principal = CreatePrincipal(
            (UserRole.NetworkManager, OrgId, null));

        var result = await AuthorizeAsync(
            principal,
            routeOrgId: OrgId,
            allowedRoles: Array.Empty<UserRole>());

        Assert.False(result);
    }

    private static async Task<bool> AuthorizeAsync(
        ClaimsPrincipal principal,
        string? routeOrgId = null,
        string? queryOrgId = null,
        string routeKey = "orgId",
        string queryKey = "orgId",
        UserRole[]? allowedRoles = null)
    {
        var httpContext = new DefaultHttpContext();

        if (routeOrgId != null)
        {
            httpContext.Request.RouteValues[routeKey] = routeOrgId;
        }

        if (queryOrgId != null)
        {
            httpContext.Request.QueryString =
                new QueryString(
                    $"?{queryKey}={Uri.EscapeDataString(queryOrgId)}");
        }

        var accessor = new HttpContextAccessor
        {
            HttpContext = httpContext
        };

        var handler = new HeatNetworkRequirementHandler(accessor);

        var requirement = new HeatNetworkRequirement(
            allowedRoles ?? Array.Empty<UserRole>());

        var context = new AuthorizationHandlerContext(
            new IAuthorizationRequirement[] { requirement },
            principal,
            resource: null);

        await handler.HandleAsync(context);

        return context.HasSucceeded;
    }

    private static ClaimsPrincipal CreatePrincipal(
        params (UserRole Role, string OrgId, string? HnId)[] mappings)
    {
        var claims = new List<Claim>
        {
            new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.RoleMappings)
        };

        foreach (var mapping in mappings)
        {
            claims.Add(new Claim(
                SecurityConstants.Claims.RoleMapping,
                JsonSerializer.Serialize(new
                {
                    mapping.OrgId,
                    mapping.HnId,
                    Role = mapping.Role.ToString()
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