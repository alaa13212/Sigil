using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Monitors;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

internal class IssueInboxService(SigilDbContext dbContext, IProjectAccessService projectAccess, IDateTime dateTime) : IIssueInboxService
{
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan NewWindow = TimeSpan.FromDays(7);
    private static readonly TimeSpan ImportanceWindow = TimeSpan.FromDays(7);

    /// <summary>Issues that are ranked by importance. The rest are less severe, or as severe with fewer events.</summary>
    private const int MaxRanked = 500;

    private const int MaxFailingMonitors = 10;

    public async Task<IssueInboxResponse> GetInboxAsync(IssueInboxQuery query)
    {
        var projects = await projectAccess.GetVisibleProjectIdsAsync();
        if (query.ProjectId is { } projectId)
            projects = projects.Where(id => id == projectId).ToList();
        if (query.TeamId is { } teamId)
            projects = await dbContext.Projects.Where(p => p.TeamId == teamId && projects.Contains(p.Id)).Select(p => p.Id).ToListAsync();
        if (projects.Count == 0) return new IssueInboxResponse([], [], [], []);

        var counts = new Dictionary<IssueInboxView, int>();
        foreach (var candidate in Enum.GetValues<IssueInboxView>())
            counts[candidate] = await Matching(candidate, projects).CountAsync();

        var items = query.View == IssueInboxView.Important
            ? await GetMostImportantAsync(projects, query.Limit)
            : await GetOrderedAsync(query.View, projects, query.Limit);

        return new IssueInboxResponse(items, counts, await dbContext.ReadCrashFreeDropsAsync(projects, dateTime.UtcNow), await GetFailingMonitorsAsync(projects));
    }

    private Task<List<FailingCronMonitor>> GetFailingMonitorsAsync(List<int> projects) =>
        dbContext.CronMonitors
            .Where(m => projects.Contains(m.ProjectId) && m.Status == CronMonitorStatus.Failing)
            .OrderByDescending(m => m.FailingSince)
            .Take(MaxFailingMonitors)
            .Select(m => new FailingCronMonitor(m.Id, m.ProjectId, m.Project!.Name, m.Slug, m.Environment,
                m.CheckIns
                    .Where(c => c.Status == CheckInStatus.Error || c.Status == CheckInStatus.Missed || c.Status == CheckInStatus.TimedOut)
                    .OrderByDescending(c => c.StartedAt)
                    .Select(c => (CheckInStatus?)c.Status)
                    .FirstOrDefault() ?? CheckInStatus.Error,
                m.FailingSince ?? m.CreatedAt))
            .ToListAsync();

    private async Task<List<IssueInboxItem>> GetOrderedAsync(IssueInboxView view, List<int> projects, int limit)
    {
        var rows = Rows(Matching(view, projects));
        rows = view switch
        {
            IssueInboxView.Active => rows.OrderByDescending(r => r.RecentEvents).ThenByDescending(r => r.LastSeen),
            IssueInboxView.New => rows.OrderByDescending(r => r.FirstSeen),
            _ => rows.OrderByDescending(r => r.LastSeen),
        };

        return (await rows.Take(limit).ToListAsync()).Select(r => ToItem(r)).ToList();
    }

    private async Task<List<IssueInboxItem>> GetMostImportantAsync(List<int> projects, int limit)
    {
        var since = dateTime.UtcNow - ImportanceWindow;

        var candidates = await Matching(IssueInboxView.Important, projects)
            .Select(i => new
            {
                i.Id,
                Level = i.MergeSet != null ? i.MergeSet.Level : i.Level,
                LastSeen = i.MergeSet != null ? i.MergeSet.LastSeen : i.LastSeen,
                IsRegressed = i.Tags.Any(t => t.TagValue!.TagKey!.Key == SystemTags.Regression),
                Events = dbContext.EventBuckets
                    .Where(b => b.BucketStart >= since &&
                                (b.IssueId == i.Id || (i.MergeSetId != null && b.Issue!.MergeSetId == i.MergeSetId)))
                    .Sum(b => (int?)b.Count) ?? 0,
            })
            .OrderByDescending(c => c.Level).ThenByDescending(c => c.Events)
            .Take(MaxRanked)
            .ToListAsync();

        // The primary issue of a merge set stands for the users of the whole set
        var ids = candidates.Select(c => c.Id).ToList();
        var users = await dbContext.Events
            .Where(e => e.Timestamp >= since && e.UserId != null)
            .Select(e => new { IssueId = e.Issue!.MergeSetId != null ? e.Issue.MergeSet!.PrimaryIssueId : e.IssueId, e.UserId })
            .Where(e => ids.Contains(e.IssueId))
            .GroupBy(e => e.IssueId)
            .Select(g => new { IssueId = g.Key, Count = g.Select(e => e.UserId).Distinct().Count() })
            .ToDictionaryAsync(u => u.IssueId, u => u.Count);

        var ranked = candidates
            .OrderByDescending(c => IssueImportance.Score(c.Level, c.Events, users.GetValueOrDefault(c.Id), c.IsRegressed))
            .ThenByDescending(c => c.LastSeen)
            .Take(limit)
            .Select(c => c.Id)
            .ToList();

        var rows = await Rows(dbContext.Issues.Where(i => ranked.Contains(i.Id))).ToDictionaryAsync(r => r.Id);
        return ranked.Where(rows.ContainsKey).Select(id => ToItem(rows[id], users.GetValueOrDefault(id))).ToList();
    }

    /// <summary>The primary issue of a merge set stands for the events of the whole set.</summary>
    private IQueryable<Row> Rows(IQueryable<Issue> issues)
    {
        var activeSince = dateTime.UtcNow - ActiveWindow;
        return issues.Select(i => new Row
        {
            Id = i.Id,
            ProjectId = i.ProjectId,
            ProjectName = i.Project!.Name,
            Title = i.Title,
            SuggestedEventMessage = i.SuggestedEventMessage,
            ExceptionType = i.ExceptionType,
            Culprit = i.Culprit,
            Level = i.MergeSet != null ? i.MergeSet.Level : i.Level,
            FirstSeen = i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen,
            LastSeen = i.MergeSet != null ? i.MergeSet.LastSeen : i.LastSeen,
            OccurrenceCount = i.MergeSet != null ? i.MergeSet.OccurrenceCount : i.OccurrenceCount,
            IsRegressed = i.Tags.Any(t => t.TagValue!.TagKey!.Key == SystemTags.Regression),
            RecentEvents = dbContext.EventBuckets
                .Where(b => b.BucketStart >= activeSince &&
                            (b.IssueId == i.Id || (i.MergeSetId != null && b.Issue!.MergeSetId == i.MergeSetId)))
                .Sum(b => (int?)b.Count) ?? 0,
        });
    }

    private static IssueInboxItem ToItem(Row r, int? affectedUsers = null) =>
        new(r.Id, r.ProjectId, r.ProjectName,
            IssueTitle.Display(r.Title, r.SuggestedEventMessage), r.ExceptionType, LoggingFrames.DisplayCulprit(r.Culprit),
            r.Level, r.FirstSeen, r.LastSeen, r.OccurrenceCount, r.RecentEvents, r.IsRegressed, affectedUsers);

    private IQueryable<Issue> Matching(IssueInboxView view, List<int> projectIds)
    {
        var open = dbContext.Issues
            .Where(i => projectIds.Contains(i.ProjectId) && i.Status == IssueStatus.Open)
            .Where(i => i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id);

        var newSince = dateTime.UtcNow - NewWindow;
        return view switch
        {
            IssueInboxView.Important => WithEventsSince(open, dateTime.UtcNow - ImportanceWindow),
            IssueInboxView.Active => WithEventsSince(open, dateTime.UtcNow - ActiveWindow),
            IssueInboxView.New => open.Where(i => (i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen) >= newSince),
            _ => open.Where(i => i.Tags.Any(t => t.TagValue!.TagKey!.Key == SystemTags.Regression)),
        };
    }

    private IQueryable<Issue> WithEventsSince(IQueryable<Issue> issues, DateTime since) =>
        issues.Where(i => dbContext.EventBuckets.Any(b => b.BucketStart >= since &&
            (b.IssueId == i.Id || (i.MergeSetId != null && b.Issue!.MergeSetId == i.MergeSetId))));

    private sealed class Row
    {
        public int Id { get; init; }
        public int ProjectId { get; init; }
        public required string ProjectName { get; init; }
        public string? Title { get; init; }
        public string? SuggestedEventMessage { get; init; }
        public string? ExceptionType { get; init; }
        public string? Culprit { get; init; }
        public Severity Level { get; init; }
        public DateTime FirstSeen { get; init; }
        public DateTime LastSeen { get; init; }
        public int OccurrenceCount { get; init; }
        public bool IsRegressed { get; init; }
        public int RecentEvents { get; init; }
    }
}
