using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

internal static class ProjectVisibilityQueries
{
    private const string AdminRoleName = "ADMIN";

    /// <summary>Users who can see a project: the members of its team, and every administrator.</summary>
    public static IQueryable<User> WhoCanSeeProject(this IQueryable<User> users, SigilDbContext dbContext, int projectId) =>
        users.Where(u =>
            u.TeamMemberships.Any(m => m.Team!.Projects.Any(p => p.Id == projectId)) ||
            dbContext.UserRoles.Any(ur => ur.UserId == u.Id &&
                dbContext.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == AdminRoleName)));
}
