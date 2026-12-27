using Microsoft.EntityFrameworkCore;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Looks up the project of an issue, an event and everything else that is addressed without it.</summary>
internal class ProjectResourceLocator(SigilDbContext dbContext) : IProjectResourceLocator
{
    public async Task<int?> FindProjectIdAsync(ProjectResource resource, string id)
    {
        if (resource == ProjectResource.SharedLink)
        {
            return Guid.TryParse(id, out var token)
                ? await FirstAsync(dbContext.SharedIssueLinks.Where(l => l.Token == token).Select(l => l.Issue!.ProjectId))
                : null;
        }

        if (!long.TryParse(id, out var number)) return null;

        return await FirstAsync(resource switch
        {
            ProjectResource.Issue => dbContext.Issues.Where(i => i.Id == number).Select(i => i.ProjectId),
            ProjectResource.Event => dbContext.Events.Where(e => e.Id == number).Select(e => e.ProjectId),
            ProjectResource.Attachment => dbContext.EventAttachments.Where(a => a.Id == number).Select(a => a.ProjectId),
            ProjectResource.Release => dbContext.Releases.Where(r => r.Id == number).Select(r => r.ProjectId),
            ProjectResource.MergeSet => dbContext.MergeSets.Where(m => m.Id == number).Select(m => m.ProjectId),
            ProjectResource.ReingestionJob => dbContext.ReingestionJobs.Where(j => j.Id == number).Select(j => j.ProjectId),
            ProjectResource.Recommendation => dbContext.ProjectRecommendations.Where(r => r.Id == number).Select(r => r.ProjectId),
            _ => throw new ArgumentOutOfRangeException(nameof(resource), resource, null),
        });
    }

    private static Task<int?> FirstAsync(IQueryable<int> projectIds) =>
        projectIds.Select(id => (int?)id).FirstOrDefaultAsync();
}
