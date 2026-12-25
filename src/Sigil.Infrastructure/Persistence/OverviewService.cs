using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Overview;
using Sigil.Domain;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

internal class OverviewService(SigilDbContext dbContext, IProjectAccessService projectAccess, IDateTime dateTime) : IOverviewService
{
    private static readonly TimeSpan LossWindow = TimeSpan.FromHours(24);

    public async Task<IngestionProblems> GetIngestionProblemsAsync(int projectId)
    {
        var since = dateTime.UtcNow - LossWindow;

        var failed = await dbContext.RawEnvelopes.CountAsync(e => e.ProjectId == projectId && e.Error != null);
        var losses = await dbContext.IngestionLosses
            .Where(l => l.ProjectId == projectId && l.Hour >= since)
            .GroupBy(l => l.Reason)
            .Select(g => new { Reason = g.Key, Count = g.Sum(l => (long)l.Count) })
            .ToDictionaryAsync(g => g.Reason, g => (int)Math.Min(g.Count, int.MaxValue));

        return new IngestionProblems(failed,
            losses.GetValueOrDefault(IngestionLossReason.RateLimited),
            losses.GetValueOrDefault(IngestionLossReason.QueueFull) + losses.GetValueOrDefault(IngestionLossReason.NotStorable),
            new SdkLosses(
                losses.GetValueOrDefault(IngestionLossReason.SdkRateLimited),
                losses.GetValueOrDefault(IngestionLossReason.SdkNotSent),
                losses.GetValueOrDefault(IngestionLossReason.SdkOverflow),
                losses.GetValueOrDefault(IngestionLossReason.SdkOther)));
    }

    public async Task<List<TeamProjectOverview>> GetTeamProjectsAsync(int teamId, int days = 7)
    {
        var visible = await projectAccess.GetVisibleProjectIdsAsync();
        var from = dateTime.UtcNow.AddDays(-days);

        var projects = await dbContext.Projects
            .Where(p => p.TeamId == teamId && visible.Contains(p.Id))
            .Select(p => new
            {
                p.Id, p.Name, p.Platform,
                Events = p.Events.Count(e => e.Timestamp >= from),
                LastEventAt = p.Events.Max(e => (DateTime?)e.Timestamp),
                Open = p.Issues.Count(i => i.Status == IssueStatus.Open && (i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id)),
                New = p.Issues.Count(i => i.Status == IssueStatus.Open && (i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id)
                                          && (i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen) >= from),
                Regressed = p.Issues.Count(i => i.Status == IssueStatus.Open && (i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id)
                                                && i.Tags.Any(t => t.TagValue!.TagKey!.Key == SystemTags.Regression)),
            })
            .ToListAsync();
        if (projects.Count == 0) return [];

        var ids = projects.Select(p => p.Id).ToList();
        var releases = await GetLatestReleasesAsync(ids);
        var quiet = await GetQuietProjectsAsync(ids);

        return projects
            .OrderByDescending(p => p.New + p.Regressed)
            .ThenByDescending(p => p.Events)
            .ThenBy(p => p.Name)
            .Select(p => new TeamProjectOverview(p.Id, p.Name, p.Platform, p.Events, p.Open, p.New, p.Regressed, p.LastEventAt,
                releases.GetValueOrDefault(p.Id), quiet.GetValueOrDefault(p.Id)))
            .ToList();
    }

    private async Task<Dictionary<int, LatestRelease>> GetLatestReleasesAsync(List<int> projectIds)
    {
        var releases = await dbContext.Releases
            .Where(r => projectIds.Contains(r.ProjectId) && !r.AwaitsFirstEvent && !dbContext.Releases.Any(later => later.ProjectId == r.ProjectId && !later.AwaitsFirstEvent &&
                (later.FirstSeenAt > r.FirstSeenAt || (later.FirstSeenAt == r.FirstSeenAt && later.Id > r.Id))))
            .Select(r => new
            {
                r.ProjectId, r.Id, r.RawName, r.FirstSeenAt,
                New = r.Events.Select(e => e.Issue!).Where(i => i.FirstSeen >= r.FirstSeenAt).Select(i => i.Id).Distinct().Count(),
                Affected = r.Events.Select(e => e.IssueId).Distinct().Count(),
            })
            .ToListAsync();

        var health = await dbContext.ReadSessionHealthAsync(releases.Select(r => r.Id).ToList(), dateTime.UtcNow);
        return releases.ToDictionary(r => r.ProjectId,
            r => new LatestRelease(r.Id, r.RawName, r.FirstSeenAt, r.New, r.Affected, health.GetValueOrDefault(r.Id)));
    }

    private async Task<Dictionary<int, QuietProject>> GetQuietProjectsAsync(List<int> projectIds)
    {
        // Buckets hold whole hours, so the silence starts with the first full hour in it
        var silentSince = dateTime.UtcNow - QuietProject.Silence;
        var since = silentSince - QuietProject.Before;

        var days = await dbContext.EventBuckets
            .Where(b => projectIds.Contains(b.Issue!.ProjectId) && b.BucketStart >= since)
            .GroupBy(b => new { b.Issue!.ProjectId, IsRecent = b.BucketStart >= silentSince, Day = b.BucketStart.Date })
            .Select(g => new { g.Key.ProjectId, g.Key.IsRecent, Events = g.Sum(b => b.Count) })
            .ToListAsync();

        // Sessions or reports of scheduled jobs still arrive, so the project is connected and has no errors
        var inUse = await dbContext.ReleaseSessions
            .Where(s => projectIds.Contains(s.Release!.ProjectId) && s.Hour >= silentSince)
            .Select(s => s.Release!.ProjectId)
            .Union(dbContext.CronMonitors.Where(m => projectIds.Contains(m.ProjectId) && m.LastCheckInAt >= silentSince).Select(m => m.ProjectId))
            .ToListAsync();

        return days
            .Where(d => !inUse.Contains(d.ProjectId))
            .GroupBy(d => d.ProjectId)
            .Select(g => new
            {
                ProjectId = g.Key,
                Quiet = QuietProject.Detect(
                    g.Where(d => d.IsRecent).Sum(d => d.Events),
                    g.Where(d => !d.IsRecent).Sum(d => d.Events),
                    g.Count(d => !d.IsRecent)),
            })
            .Where(p => p.Quiet is not null)
            .ToDictionary(p => p.ProjectId, p => p.Quiet!);
    }
}
