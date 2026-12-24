using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Application.Models.Issues;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

internal class IssueInboxService(SigilDbContext dbContext, IProjectAccessService projectAccess, IDateTime dateTime) : IIssueInboxService
{
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan NewWindow = TimeSpan.FromDays(7);

    public async Task<IssueInboxResponse> GetInboxAsync(IssueInboxView view, Guid userId, int limit)
    {
        var visible = await projectAccess.GetVisibleProjectIdsAsync();
        if (visible.Count == 0) return new IssueInboxResponse([], []);

        var activeSince = dateTime.UtcNow - ActiveWindow;

        var counts = new Dictionary<IssueInboxView, int>();
        foreach (var candidate in Enum.GetValues<IssueInboxView>())
            counts[candidate] = await Matching(candidate, visible, userId, activeSince).CountAsync();

        // The primary issue of a merge set stands for the events of the whole set
        var rows = Matching(view, visible, userId, activeSince).Select(i => new
        {
            i.Id,
            i.ProjectId,
            ProjectName = i.Project!.Name,
            i.Title,
            i.SuggestedEventMessage,
            i.ExceptionType,
            i.Culprit,
            Level = i.MergeSet != null ? i.MergeSet.Level : i.Level,
            FirstSeen = i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen,
            LastSeen = i.MergeSet != null ? i.MergeSet.LastSeen : i.LastSeen,
            OccurrenceCount = i.MergeSet != null ? i.MergeSet.OccurrenceCount : i.OccurrenceCount,
            RecentEvents = dbContext.EventBuckets
                .Where(b => b.BucketStart >= activeSince &&
                            (b.IssueId == i.Id || (i.MergeSetId != null && b.Issue!.MergeSetId == i.MergeSetId)))
                .Sum(b => (int?)b.Count) ?? 0,
        });

        rows = view switch
        {
            IssueInboxView.Active => rows.OrderByDescending(r => r.RecentEvents).ThenByDescending(r => r.LastSeen),
            IssueInboxView.New => rows.OrderByDescending(r => r.FirstSeen),
            _ => rows.OrderByDescending(r => r.LastSeen),
        };

        var items = await rows.Take(limit).ToListAsync();

        return new IssueInboxResponse(
            items.Select(r => new IssueInboxItem(r.Id, r.ProjectId, r.ProjectName,
                IssueTitle.Display(r.Title, r.SuggestedEventMessage), r.ExceptionType, LoggingFrames.DisplayCulprit(r.Culprit),
                r.Level, r.FirstSeen, r.LastSeen, r.OccurrenceCount, r.RecentEvents)).ToList(),
            counts);
    }

    private IQueryable<Issue> Matching(IssueInboxView view, List<int> projectIds, Guid userId, DateTime activeSince)
    {
        var open = dbContext.Issues
            .Where(i => projectIds.Contains(i.ProjectId) && i.Status == IssueStatus.Open)
            .Where(i => i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id);

        var newSince = dateTime.UtcNow - NewWindow;
        return view switch
        {
            IssueInboxView.Active => open.Where(i => dbContext.EventBuckets.Any(b => b.BucketStart >= activeSince &&
                (b.IssueId == i.Id || (i.MergeSetId != null && b.Issue!.MergeSetId == i.MergeSetId)))),
            IssueInboxView.New => open.Where(i => (i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen) >= newSince),
            IssueInboxView.Regressed => open.Where(i => i.Tags.Any(t => t.TagValue!.TagKey!.Key == SystemTags.Regression)),
            _ => open.Where(i => i.AssignedToId == userId),
        };
    }
}
