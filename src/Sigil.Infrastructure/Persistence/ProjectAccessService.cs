using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Resolves which projects and teams the current user can reach.</summary>
internal class ProjectAccessService(SigilDbContext dbContext, ICurrentUserService currentUserService) : IProjectAccessService, IUserAccessService
{
    private const string AdminRole = "Admin";

    public async Task<List<int>> GetVisibleProjectIdsAsync()
    {
        var user = await currentUserService.GetCurrentUserAsync();
        if (user is null) return [];

        if (IsAdmin(user))
            return await dbContext.Projects.Select(p => p.Id).ToListAsync();

        var teamIds = await dbContext.TeamMemberships
            .Where(m => m.UserId == user.Id)
            .Select(m => m.TeamId)
            .ToListAsync();

        if (teamIds.Count == 0) return [];

        return await dbContext.Projects
            .Where(p => p.TeamId.HasValue && teamIds.Contains(p.TeamId.Value))
            .Select(p => p.Id)
            .ToListAsync();
    }

    public async Task<List<int>> FilterVisibleIssuesAsync(IReadOnlyCollection<int> issueIds)
    {
        var visible = await GetVisibleProjectIdsAsync();
        return await dbContext.Issues
            .Where(i => issueIds.Contains(i.Id) && visible.Contains(i.ProjectId))
            .Select(i => i.Id)
            .ToListAsync();
    }

    public async Task<UserAccess> GetAccessAsync()
    {
        var user = await currentUserService.GetCurrentUserAsync();
        if (user is null)
            return new UserAccess(false, new Dictionary<int, TeamRole>(), new Dictionary<int, TeamRole>());

        var teams = await dbContext.TeamMemberships
            .Where(m => m.UserId == user.Id)
            .ToDictionaryAsync(m => m.TeamId, m => m.Role);

        var teamIds = teams.Keys.ToList();
        var projects = await dbContext.Projects
            .Where(p => p.TeamId.HasValue && teamIds.Contains(p.TeamId.Value))
            .Select(p => new { p.Id, TeamId = p.TeamId!.Value })
            .ToListAsync();

        return new UserAccess(IsAdmin(user), teams, projects.ToDictionary(p => p.Id, p => teams[p.TeamId]));
    }

    private static bool IsAdmin(UserInfo user) =>
        user.Roles.Any(role => string.Equals(role, AdminRole, StringComparison.OrdinalIgnoreCase));
}
