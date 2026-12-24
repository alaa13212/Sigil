using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Auth;

namespace Sigil.Server.Authorization;

/// <summary>
/// Checks the role of the caller in the project or team a request is about. The project comes from the route or, when
/// the route names an issue, an event or the like, from <see cref="OwnedByProjectAttribute"/>.
/// </summary>
public class SigilPermissionHandler(ITeamRoleService teamService, IProjectResourceLocator locator, IHttpContextAccessor httpContextAccessor)
    : AuthorizationHandler<SigilPermissionRequirement>
{
    /// <summary>Route parameter that names the project.</summary>
    public const string ProjectKey = "projectId";

    /// <summary>Route parameter that names the team.</summary>
    public const string TeamKey = "teamId";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, SigilPermissionRequirement requirement)
    {
        // Answered with 401 and without a look at the database
        if (GetUserId(context.User) is not { } userId) return Task.CompletedTask;

        switch (requirement.Permission)
        {
            case SigilPermissions.CanAccessAdmin or SigilPermissions.CanInviteUsers:
                if (context.User.IsInRole("Admin"))
                    context.Succeed(requirement);
                return Task.CompletedTask;

            case SigilPermissions.CanViewTeam or SigilPermissions.CanManageTeam:
                return CheckTeamAsync(context, requirement, userId);

            default:
                return CheckProjectAsync(context, requirement, userId);
        }
    }

    private async Task CheckProjectAsync(AuthorizationHandlerContext context, SigilPermissionRequirement requirement, Guid userId)
    {
        var projectIds = await FindProjectIdsAsync();
        if (projectIds.Count == 0) return; // the endpoint does not say what it is about

        // A missing resource, or one that is not in the project the route names. Administrators get the same answer.
        if (projectIds.Distinct().Count() > 1 || projectIds[0] is not { } projectId)
        {
            context.Fail(new HiddenResourceReason(this));
            return;
        }

        if (HasEverywhere(context.User, requirement.Permission))
        {
            context.Succeed(requirement);
            return;
        }

        var role = await teamService.GetUserRoleForProjectAsync(userId, projectId);
        if (RolePermissions.Allows(role, requirement.Permission))
            context.Succeed(requirement);
        else if (!RolePermissions.Allows(role, SigilPermissions.CanViewProject) && !HasEverywhere(context.User, SigilPermissions.CanViewProject))
            context.Fail(new HiddenResourceReason(this));
    }

    private async Task CheckTeamAsync(AuthorizationHandlerContext context, SigilPermissionRequirement requirement, Guid userId)
    {
        if (!int.TryParse(GetRouteValue(TeamKey), out var teamId)) return;

        if (HasEverywhere(context.User, requirement.Permission))
        {
            context.Succeed(requirement);
            return;
        }

        var role = await teamService.GetUserRoleForTeamAsync(userId, teamId);
        if (RolePermissions.Allows(role, requirement.Permission))
            context.Succeed(requirement);
        else if (!RolePermissions.Allows(role, SigilPermissions.CanViewTeam) && !HasEverywhere(context.User, SigilPermissions.CanViewTeam))
            context.Fail(new HiddenResourceReason(this));
    }

    /// <summary>Projects the route is about, with <c>null</c> for a resource that does not exist.</summary>
    private async Task<List<int?>> FindProjectIdsAsync()
    {
        var projectIds = new List<int?>();

        if (GetRouteValue(ProjectKey) is { } named)
            projectIds.Add(int.TryParse(named, out var projectId) ? projectId : null);

        var resources = httpContextAccessor.HttpContext?.GetEndpoint()?.Metadata.GetOrderedMetadata<OwnedByProjectAttribute>() ?? [];
        foreach (var owned in resources)
            projectIds.Add(GetRouteValue(owned.RouteKey) is { } id ? await locator.FindProjectIdAsync(owned.Resource, id) : null);

        return projectIds;
    }

    /// <summary>
    /// Whether the caller has <paramref name="permission"/> everywhere: an administrator has all of them, and the API
    /// token of one may read what its owner can see.
    /// </summary>
    private static bool HasEverywhere(ClaimsPrincipal user, string permission) =>
        user.IsInRole("Admin") ||
        (permission is SigilPermissions.CanViewProject or SigilPermissions.CanViewTeam &&
         user.HasClaim(ApiTokenAuthenticationHandler.ReadsEverythingClaim, bool.TrueString));

    private string? GetRouteValue(string key) => httpContextAccessor.HttpContext?.GetRouteValue(key)?.ToString();

    private static Guid? GetUserId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
