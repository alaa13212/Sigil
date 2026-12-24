using Sigil.Domain.Enums;

namespace Sigil.Application.Authorization;

/// <summary>What each team role may do. The server enforces it and the interface uses it to offer only what will work.</summary>
public static class RolePermissions
{
    /// <summary>Returns whether a member with <paramref name="role"/> has the project or team permission.</summary>
    /// <param name="role">Role in the team that owns the project, or <c>null</c> when the user is not in it.</param>
    /// <param name="permission">One of the project-scoped or team-scoped <see cref="SigilPermissions"/>.</param>
    public static bool Allows(TeamRole? role, string permission) => permission switch
    {
        SigilPermissions.CanViewProject   => role is not null,
        SigilPermissions.CanEditIssue     => role is TeamRole.Member or TeamRole.Admin or TeamRole.Owner,
        SigilPermissions.CanDeleteIssue   => role is TeamRole.Admin or TeamRole.Owner,
        SigilPermissions.CanManageProject => role is TeamRole.Admin or TeamRole.Owner,
        SigilPermissions.CanDeleteProject => role is TeamRole.Owner,
        SigilPermissions.CanViewTeam      => role is not null,
        SigilPermissions.CanManageTeam    => role is TeamRole.Admin or TeamRole.Owner,
        SigilPermissions.CanManageTeamOwners => role is TeamRole.Owner,
        _                                 => false
    };
}
