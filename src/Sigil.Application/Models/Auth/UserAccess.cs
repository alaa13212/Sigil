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

    private static TeamRole? RoleIn(IReadOnlyDictionary<int, TeamRole> roles, int id) =>
        roles.TryGetValue(id, out var role) ? role : null;
}
