using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Opens issues again that were ignored only until something happens. Merged issues count, and open, together.</summary>
internal class IssueIgnoreLimits(SigilDbContext dbContext, IIssueActivityLogger activityLogger, IIssueCache issueCache, IDateTime dateTime)
{
    /// <summary>Opens those of <paramref name="issueIds"/> whose new events reached the limit, and returns them.</summary>
    /// <param name="newEvents">The events that just arrived, by issue.</param>
    public async Task<HashSet<int>> ReopenReachedAsync(IReadOnlyCollection<int> issueIds, IReadOnlyDictionary<int, EventIdRange>? newEvents = null, CancellationToken ct = default)
    {
        var limited = await dbContext.Issues.AsNoTracking()
            .Where(i => issueIds.Contains(i.Id) && i.Status == IssueStatus.Ignored && i.IgnoredAt != null
                        && (i.IgnoredUntilEvents != null || i.IgnoredUntilUsers != null || i.IgnoredUntilDailyEvents != null))
            .ToListAsync(ct);

        var reopened = new HashSet<int>();
        foreach (var issue in limited)
        {
            if (reopened.Contains(issue.Id) || await ReachedLimitAsync(issue, ct) is not { } reason) continue;
            var firstNewId = newEvents?.GetValueOrDefault(issue.Id)?.First;
            var cameBackAt = await dbContext.Events.Where(e => e.Id == firstNewId).Select(e => (DateTime?)e.ReceivedAt).FirstOrDefaultAsync(ct);
            reopened.UnionWith(await ReopenAsync(issue, reason, cameBackAt ?? dateTime.UtcNow, ct));
        }

        reopened.IntersectWith(issueIds);
        return reopened;
    }

    /// <summary>Opens every issue that was ignored until a time that has come.</summary>
    public async Task ReopenExpiredAsync(CancellationToken ct = default)
    {
        var now = dateTime.UtcNow;
        var expired = await dbContext.Issues.AsNoTracking()
            .Where(i => i.Status == IssueStatus.Ignored && i.IgnoredUntil <= now)
            .ToListAsync(ct);

        var reopened = new HashSet<int>();
        foreach (var issue in expired)
        {
            if (!reopened.Contains(issue.Id))
                reopened.UnionWith(await ReopenAsync(issue, "The time it was ignored for is over.", null, ct));
        }
    }

    /// <summary>How many events a day are an escalation of <paramref name="issue"/>, going by its last week.</summary>
    public async Task<int> GetEscalationThresholdAsync(Issue issue)
    {
        var now = dateTime.UtcNow;
        var since = now - IssueEscalation.History;
        var buckets = await dbContext.EventBuckets
            .Where(b => (b.IssueId == issue.Id || (issue.MergeSetId != null && b.Issue!.MergeSetId == issue.MergeSetId)) && b.BucketStart > since)
            .Select(b => new { b.BucketStart, b.Count })
            .ToListAsync();
        return IssueEscalation.Threshold(buckets.Select(b => (b.BucketStart, b.Count)), now);
    }

    private async Task<string?> ReachedLimitAsync(Issue issue, CancellationToken ct)
    {
        var ignoredAt = issue.IgnoredAt!.Value;
        var events = dbContext.Events.Where(e => e.IssueId == issue.Id || (issue.MergeSetId != null && e.Issue!.MergeSetId == issue.MergeSetId));

        if (issue.IgnoredUntilEvents is { } maxEvents
            && await events.Where(e => e.ReceivedAt >= ignoredAt).Take(maxEvents).CountAsync(ct) >= maxEvents)
            return maxEvents == 1 ? "An event arrived after it was ignored." : Text($"{maxEvents:N0} events arrived after it was ignored.");

        if (issue.IgnoredUntilUsers is { } maxUsers
            && await events.Where(e => e.ReceivedAt >= ignoredAt && e.UserId != null).Select(e => e.UserId).Distinct().Take(maxUsers).CountAsync(ct) >= maxUsers)
            return maxUsers == 1 ? "It affected a user after it was ignored." : Text($"It affected {maxUsers:N0} users after it was ignored.");

        if (issue.IgnoredUntilDailyEvents is { } maxDaily)
        {
            var dayAgo = dateTime.UtcNow - IssueEscalation.Period;
            var since = ignoredAt > dayAgo ? ignoredAt : dayAgo;
            if (await events.Where(e => e.ReceivedAt >= since).Take(maxDaily).CountAsync(ct) >= maxDaily)
                return Text($"It escalated to {maxDaily:N0} events within 24 hours.");
        }

        return null;
    }

    private async Task<List<int>> ReopenAsync(Issue issue, string reason, DateTime? cameBackAt, CancellationToken ct)
    {
        // The time also tells whether somebody ignored it anew in the meantime
        var ignoredAt = issue.IgnoredAt;
        var affected = dbContext.Issues.Where(i => (i.Id == issue.Id || (issue.MergeSetId != null && i.MergeSetId == issue.MergeSetId))
                                                   && i.Status == IssueStatus.Ignored && i.IgnoredAt == ignoredAt);
        var ids = await affected.Select(i => i.Id).ToListAsync(ct);

        var updated = await affected.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.Status, IssueStatus.Open)
            .SetProperty(i => i.CameBackAt, cameBackAt)
            .ClearIgnore(), ct);
        if (updated == 0) return [];

        issueCache.InvalidateAll();
        foreach (var id in ids)
            await activityLogger.LogActivityAsync(id, IssueActivityAction.Unresolved, message: reason);
        return ids;
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

internal static class IssueIgnoreExtensions
{
    /// <summary>Forgets when and until when the issues were ignored.</summary>
    public static UpdateSettersBuilder<Issue> ClearIgnore(this UpdateSettersBuilder<Issue> setters) => setters
        .SetProperty(i => i.IgnoredAt, (DateTime?)null)
        .SetProperty(i => i.IgnoredUntil, (DateTime?)null)
        .SetProperty(i => i.IgnoredUntilEvents, (int?)null)
        .SetProperty(i => i.IgnoredUntilUsers, (int?)null)
        .SetProperty(i => i.IgnoredUntilDailyEvents, (int?)null);

    /// <summary>Gives merged issues the status of <paramref name="source"/>, including how it was resolved and until when it is ignored.</summary>
    public static UpdateSettersBuilder<Issue> CopyStatus(this UpdateSettersBuilder<Issue> setters, Issue source) => setters
        .SetProperty(i => i.Status, source.Status)
        .SetProperty(i => i.ResolvedAt, source.ResolvedAt)
        .SetProperty(i => i.ResolvedById, source.ResolvedById)
        .SetProperty(i => i.ResolvedInReleaseId, source.ResolvedInReleaseId)
        .SetProperty(i => i.CameBackAt, source.CameBackAt)
        .SetProperty(i => i.IgnoredAt, source.IgnoredAt)
        .SetProperty(i => i.IgnoredUntil, source.IgnoredUntil)
        .SetProperty(i => i.IgnoredUntilEvents, source.IgnoredUntilEvents)
        .SetProperty(i => i.IgnoredUntilUsers, source.IgnoredUntilUsers)
        .SetProperty(i => i.IgnoredUntilDailyEvents, source.IgnoredUntilDailyEvents);

    public static void ClearIgnore(this Issue issue)
    {
        issue.IgnoredAt = null;
        issue.IgnoredUntil = null;
        issue.IgnoredUntilEvents = null;
        issue.IgnoredUntilUsers = null;
        issue.IgnoredUntilDailyEvents = null;
    }

    public static IgnoreUntil? GetIgnoreUntil(this Issue issue) => issue.IsIgnoredTemporarily
        ? new IgnoreUntil(issue.IgnoredUntil, issue.IgnoredUntilEvents, issue.IgnoredUntilUsers, issue.IgnoredUntilDailyEvents.HasValue)
        : null;
}
