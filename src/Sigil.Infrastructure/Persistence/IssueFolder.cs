using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Combines issues that turned out to be one, without losing what the team did with either.</summary>
internal class IssueFolder(SigilDbContext dbContext, IIssueActivityLogger activityLogger)
{
    /// <summary>
    /// Moves the comments, history, bookmarks and links of <paramref name="sourceId"/> to <paramref name="targetId"/>
    /// and deletes the source. Its events must have been moved already.
    /// </summary>
    public async Task FoldAsync(int sourceId, int targetId, Guid? userId, CancellationToken ct)
    {
        var source = await dbContext.Issues.AsNoTracking().FirstAsync(i => i.Id == sourceId, ct);
        var target = await dbContext.Issues.AsNoTracking().FirstAsync(i => i.Id == targetId, ct);

        await FoldTriageAsync(source, target, ct);

        await dbContext.IssueActivities
            .Where(a => a.IssueId == sourceId && a.Action != IssueActivityAction.Created)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.IssueId, targetId), ct);
        await dbContext.SharedIssueLinks.Where(l => l.IssueId == sourceId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.IssueId, targetId), ct);
        await dbContext.AlertHistory.Where(h => h.IssueId == sourceId)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.IssueId, targetId), ct);
        await dbContext.ReingestionJobs.Where(j => j.IssueId == sourceId)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.IssueId, targetId), ct);

        await FoldUserStatesAsync(sourceId, targetId, ct);
        var droppedLinks = await FoldExternalLinksAsync(sourceId, targetId, ct);

        if (source.MergeSetId is { } mergeSetId)
        {
            if (target.MergeSetId is null)
                await dbContext.Issues.Where(i => i.Id == targetId)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.MergeSetId, mergeSetId), ct);
            await LeaveMergeSetAsync(sourceId, mergeSetId, targetId, ct);
        }

        await dbContext.Issues.Where(i => i.Id == sourceId).ExecuteDeleteAsync(ct);

        var message = $"Combined with issue #{sourceId}, which had the same error.";
        if (droppedLinks.Count > 0)
            message += $" It was also linked to {string.Join(", ", droppedLinks)}.";
        await activityLogger.LogActivityAsync(targetId, IssueActivityAction.Merged, userId, message);
    }

    /// <summary>
    /// Takes an issue that is about to be deleted out of its group. The group gets another primary issue when it
    /// needs one, and goes away when fewer than two issues are left.
    /// </summary>
    public async Task LeaveMergeSetAsync(int issueId, int mergeSetId, int? preferredPrimaryId, CancellationToken ct)
    {
        await dbContext.Issues.Where(i => i.Id == issueId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.MergeSetId, (int?)null), ct);

        var remaining = await dbContext.Issues.Where(i => i.MergeSetId == mergeSetId)
            .OrderBy(i => i.FirstSeen).Select(i => i.Id).ToListAsync(ct);

        if (remaining.Count < 2)
        {
            await dbContext.Issues.Where(i => i.MergeSetId == mergeSetId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.MergeSetId, (int?)null), ct);
            await dbContext.MergeSets.Where(m => m.Id == mergeSetId).ExecuteDeleteAsync(ct);
            return;
        }

        var primaryId = preferredPrimaryId is { } preferred && remaining.Contains(preferred) ? preferred : remaining[0];
        await dbContext.MergeSets.Where(m => m.Id == mergeSetId && m.PrimaryIssueId == issueId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.PrimaryIssueId, primaryId), ct);
    }

    private async Task FoldTriageAsync(Issue source, Issue target, CancellationToken ct)
    {
        var priority = source.Priority > target.Priority ? source.Priority : target.Priority;
        var ownerId = target.AssignedToId ?? source.AssignedToId;
        await dbContext.Issues.Where(i => i.Id == target.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Priority, priority)
                .SetProperty(i => i.AssignedToId, ownerId), ct);

        // An error that one of the two still had open is not dealt with
        if (source.Status == IssueStatus.Open && target.Status != IssueStatus.Open)
            await dbContext.Issues.Where(i => i.Id == target.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.Status, IssueStatus.Open)
                    .SetProperty(i => i.ResolvedAt, (DateTime?)null)
                    .SetProperty(i => i.ResolvedById, (Guid?)null)
                    .SetProperty(i => i.ResolvedInReleaseId, (int?)null), ct);
    }

    private async Task FoldUserStatesAsync(int sourceId, int targetId, CancellationToken ct)
    {
        await dbContext.Database.ExecuteSqlAsync(
            $"""
             UPDATE "UserIssueStates" t
             SET "IsBookmarked" = t."IsBookmarked" OR s."IsBookmarked",
                 "BookmarkedAt" = COALESCE(t."BookmarkedAt", s."BookmarkedAt"),
                 "LastViewedAt" = GREATEST(t."LastViewedAt", s."LastViewedAt")
             FROM "UserIssueStates" s
             WHERE t."IssueId" = {targetId} AND s."IssueId" = {sourceId} AND s."UserId" = t."UserId"
             """, ct);
        await dbContext.UserIssueStates
            .Where(s => s.IssueId == sourceId
                        && !dbContext.UserIssueStates.Any(t => t.IssueId == targetId && t.UserId == s.UserId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IssueId, targetId), ct);
    }

    /// <summary>An issue has one link per tracker, so a second one cannot move. Returns the URLs left behind.</summary>
    private async Task<List<string>> FoldExternalLinksAsync(int sourceId, int targetId, CancellationToken ct)
    {
        await dbContext.ExternalIssueLinks
            .Where(l => l.IssueId == sourceId
                        && !dbContext.ExternalIssueLinks.Any(t => t.IssueId == targetId && t.TrackerType == l.TrackerType))
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.IssueId, targetId), ct);
        return await dbContext.ExternalIssueLinks.Where(l => l.IssueId == sourceId)
            .Select(l => l.ExternalUrl).ToListAsync(ct);
    }
}
