using Sigil.Application.Authorization;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Auth;

/// <summary>What the signed-in user can reach, and with which role.</summary>
/// <param name="IsAdmin">Whether the user administers the instance, which grants everything.</param>
/// <param name="Teams">Role of the user by team id.</param>
/// <param name="Projects">Role of the user by project id, through the team that owns the project.</param>
public record UserAccess(bool IsAdmin, IReadOnlyDictionary<int, TeamRole> Teams, IReadOnlyDictionary<int, TeamRole> Projects)
{
    /// <summary>Returns whether the user has a project-scoped <see cref="SigilPermissions"/> permission.</summary>
    public bool OnProject(int projectId, string permission) => IsAdmin || RolePermissions.Allows(RoleIn(Projects, projectId), permission);

    /// <summary>Returns whether the user has a team-scoped <see cref="SigilPermissions"/> permission.</summary>
    public bool OnTeam(int teamId, string permission) => IsAdmin || RolePermissions.Allows(RoleIn(Teams, teamId), permission);

    /// <summary>
    /// Whether the server lets the user act through a route that names an issue, an event or a job but not its
    /// project: comments, source context, tickets, re-ingesting one issue and cancelling a job. It cannot look up a
    /// role without the project, so it refuses everybody but administrators.
    /// </summary>
    public bool ReachesRoutesWithoutProject => IsAdmin;

    private static TeamRole? RoleIn(IReadOnlyDictionary<int, TeamRole> roles, int id) =>
        roles.TryGetValue(id, out var role) ? role : null;
}
