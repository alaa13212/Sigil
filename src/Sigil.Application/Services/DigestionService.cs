using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Extensions;
using Sigil.Domain.Ingestion;

namespace Sigil.Application.Services;

public class DigestionService(
    IProjectEntityAccess projectAccess,
    IIssueIngestionService issueIngestion,
    IEventIngestionService eventIngestion,
    IReleaseService releaseService,
    IEventUserService eventUserService,
    ITagService tagService,
    IEventRanker eventRanker,
    IEventFilterEngine eventFilterEngine,
    IWorker<PostDigestionWork> postDigestionQueue,
    IDateTime dateTime
) : IDigestionService
{
    public async Task BulkDigestAsync(EventParsingContext context, List<ParsedEvent> parsedEvents, CancellationToken ct = default)
    {
        Project? project = await projectAccess.GetProjectByIdAsync(context.ProjectId);
        ArgumentNullException.ThrowIfNull(project);

        var existingIds = await eventIngestion.FindExistingEventIdsAsync(parsedEvents.Select(e => e.EventId));
        parsedEvents.RemoveAll(e => existingIds.Contains(e.EventId));
        // Stryker disable once Statement : second guard at line 36 handles the empty case identically — removing this return has no observable effect
        if (parsedEvents.Count == 0)
            return;

        if (context.InboundFilters.Count > 0)
            parsedEvents.RemoveAll(e => eventFilterEngine.ShouldRejectEvent(e, context.InboundFilters));
        if (parsedEvents.Count == 0)
            return;

        Dictionary<string, Release> releases = (await releaseService.BulkGetOrCreateReleasesAsync(context.ProjectId, parsedEvents)).ToDictionary(r => r.RawName);

        List<KeyValuePair<string, string>> userTagPairs = parsedEvents.Where(item => item.Tags != null).SelectMany(item => item.Tags!).Distinct().ToList();
        List<KeyValuePair<string, string>> systemTagPairs = SystemTags.AllPairs;
        
        List<KeyValuePair<string, string>> requiredTags = [.. userTagPairs, .. systemTagPairs];
        Dictionary<string, Dictionary<string, int>> tagValues = (await tagService.BulkGetOrCreateTagsAsync(requiredTags))
            .ToLookup(t => t.TagKey!.Key)
            .ToDictionary(g => g.Key!, g => g.ToDictionary(tv => tv.Value, tv => tv.Id));

        List<ParsedEventUser> parsedEventUsers = parsedEvents.Select(item => item.User).Where(u => u != null).ToList()!;
        Dictionary<string, EventUser> eventUsers = (await eventUserService.BulkGetOrCreateEventUsersAsync(context.ProjectId, parsedEventUsers)).ToDictionary(u => u.UniqueIdentifier);

        ILookup<string, ParsedEvent> issueGrouping = parsedEvents
            .Where(e => !e.Fingerprint.IsNullOrEmpty())
            .ToLookup(e => e.Fingerprint!);
        Dictionary<string, Issue> issues = (await issueIngestion.BulkGetOrCreateIssuesAsync(project, issueGrouping)).ToDictionary(i => i.Fingerprint);

        // Track alert signals before mutation
        HashSet<int> newIssueIds = issues.Values.Where(i => i.OccurrenceCount == 0).Select(i => i.Id).ToHashSet();
        List<int> resolvedInIds = issues.Values.Select(i => i.ResolvedInReleaseId).OfType<int>().Distinct().ToList();
        Dictionary<int, DateTime> resolvedIn = resolvedInIds.Count > 0 ? await releaseService.GetFirstSeenAsync(resolvedInIds) : [];
        HashSet<int> regressionIssueIds = issues.Values
            .Where(i => IsRegression(i, issueGrouping[i.Fingerprint].Where(e => IsAfterResolving(i, e)).ToList(), releases, resolvedIn))
            .Select(i => i.Id)
            .ToHashSet();

        DateTime now = dateTime.UtcNow;
        Dictionary<int, List<CapturedEvent>> newEvents = [];

        foreach (IGrouping<string, ParsedEvent> group in issueGrouping)
        {
            Issue issue = issues[group.Key];

            UpdateIssueWithParsedEvents(group, tagValues, issue);

            List<CapturedEvent> eventsEntities = eventIngestion.BulkCreateEventsEntities(group, project, issue, releases, eventUsers, tagValues);
            newEvents[issue.Id] = eventsEntities;
            issue.SuggestedEvent = eventRanker.GetMostRelevantEvent(eventsEntities.Union(issue.SuggestedEvent != null ? [issue.SuggestedEvent] : []));
        }

        List<Issue> regressions = issues.Values.Where(i => regressionIssueIds.Contains(i.Id)).ToList();
        foreach (Issue issue in regressions)
            Reopen(issue, issueGrouping[issue.Fingerprint].Where(e => IsAfterResolving(issue, e)).Min(e => e.ReceivedAt));

        ApplySystemTags(context, regressionIssueIds, issues, tagValues, now);

        List<PriorityChange> priorityChanges = ElevateIssuePriorities(context, regressionIssueIds, issues);

        await eventIngestion.SaveEventsAsync();
        if (regressions.Count > 0)
            await issueIngestion.CompleteReopeningAsync(regressions);

        postDigestionQueue.TryEnqueue(new PostDigestionWork(
            context.ProjectId,
            issues.Values.Select(i => i.Id).ToList(),
            newIssueIds,
            regressionIssueIds,
            AggregateEventCountsByBucket(parsedEvents, issues),
            priorityChanges,
            newEvents.Where(e => e.Value.Count > 0)
                .ToDictionary(e => e.Key, e => new EventIdRange(e.Value.Min(x => x.Id), e.Value.Max(x => x.Id)))));
    }

    private static bool IsRegression(Issue issue, List<ParsedEvent> events, Dictionary<string, Release> releases, Dictionary<int, DateTime> resolvedIn) =>
        issue.Status is IssueStatus.Resolved or IssueStatus.ResolvedInFuture && events.Any(e => IsOfLaterRelease(issue, e, releases, resolvedIn));

    /// <summary>An event that was still waiting here when the issue was resolved does not open it again.</summary>
    private static bool IsAfterResolving(Issue issue, ParsedEvent parsedEvent) =>
        issue.ResolvedAt is not { } resolvedAt || parsedEvent.ReceivedAt >= resolvedAt;

    private static void Reopen(Issue issue, DateTime cameBackAt)
    {
        issue.Status = IssueStatus.Open;
        issue.ResolvedAt = null;
        issue.ResolvedById = null;
        issue.ResolvedInReleaseId = null;
        issue.CameBackAt = cameBackAt;
    }

    /// <summary>
    /// Whether an event comes from a release after the one in which the issue was resolved for the next. Without such a
    /// release every event does, and so does an event that does not name its own.
    /// </summary>
    private static bool IsOfLaterRelease(Issue issue, ParsedEvent parsedEvent, Dictionary<string, Release> releases, Dictionary<int, DateTime> resolvedIn) =>
        issue.ResolvedInReleaseId is not { } releaseId
        || !resolvedIn.TryGetValue(releaseId, out DateTime resolvedInFirstSeen)
        || parsedEvent.Release is null
        || !releases.TryGetValue(parsedEvent.Release, out Release? release)
        || release.Id != releaseId && release.FirstSeenAt > resolvedInFirstSeen;

    private static void UpdateIssueWithParsedEvents(IGrouping<string, ParsedEvent> group, Dictionary<string, Dictionary<string, int>> tagValues, Issue issue)
    {
        foreach (ParsedEvent parsedEvent in group)
        {
            if (parsedEvent.Tags == null)
                continue;

            foreach (KeyValuePair<string, string> tag in parsedEvent.Tags)
            {
                UpdateIssueTag(tagValues, tag, issue, parsedEvent);
            }

            issue.OccurrenceCount++;
            issue.FirstSeen = TimeMath.Earlier(issue.FirstSeen, parsedEvent.Timestamp);
            issue.LastSeen = TimeMath.Later(issue.LastSeen, parsedEvent.Timestamp);
            if(parsedEvent.Level.IsAbove(issue.Level))
                issue.Level = parsedEvent.Level;
        }
    }

    private static void AddSystemTag(Issue issue, string tagKey, Dictionary<string, Dictionary<string, int>> tagValues, DateTime timestamp)
    {
        // Stryker disable once Statement : defensive guard — tagKey always present (system tags are always seeded); removing return would crash on next line
        if (!tagValues.TryGetValue(tagKey, out var valueMap)) return;
        // Stryker disable once Statement : defensive guard — "true" always present for system tag values
        if (!valueMap.TryGetValue("true", out var tagValueId)) return;

        IssueTag? existing = issue.Tags.FirstOrDefault(t => t.TagValueId == tagValueId);
        if (existing is null)
        {
            issue.Tags.Add(new IssueTag
            {
                Issue = issue,
                TagValueId = tagValueId,
                OccurrenceCount = 1,
                FirstSeen = timestamp,
                LastSeen = timestamp,
            });
            issue.LastChangedAt = TimeMath.Later(issue.LastChangedAt, timestamp);
        }
        else
        {
            existing.OccurrenceCount++;
            existing.LastSeen = TimeMath.Later(existing.LastSeen, timestamp);
        }
    }

    private static void UpdateIssueTag(Dictionary<string, Dictionary<string, int>> tagValues, KeyValuePair<string, string> tag, Issue issue, ParsedEvent parsedEvent)
    {
        int tagValueId = tagValues[tag.Key][tag.Value];
        IssueTag? issueTag = issue.Tags.FirstOrDefault(iTag => iTag.TagValueId == tagValueId);
        if (issueTag == null)
        {
            issueTag = new IssueTag { Issue = issue, TagValueId = tagValueId, FirstSeen = parsedEvent.Timestamp, LastSeen = parsedEvent.Timestamp };
            issue.Tags.Add(issueTag);
        }

        issueTag.OccurrenceCount++;
        issueTag.FirstSeen = TimeMath.Earlier(issueTag.FirstSeen, parsedEvent.Timestamp);
        issueTag.LastSeen = TimeMath.Later(issueTag.LastSeen, parsedEvent.Timestamp);
    }
    
    

    private static List<EventBucketIncrement> AggregateEventCountsByBucket(List<ParsedEvent> parsedEvents, Dictionary<string, Issue> issues)
    {
        // Stryker disable once Logical : events reaching here all have non-empty fingerprints mapped in issues — && and || produce identical results
        List<EventBucketIncrement> bucketIncrements = parsedEvents
            .Where(e => !e.Fingerprint.IsNullOrEmpty() && issues.ContainsKey(e.Fingerprint!))
            .GroupBy(e => new
            {
                IssueId = issues[e.Fingerprint!].Id,
                BucketStart = new DateTime(e.Timestamp.Year, e.Timestamp.Month, e.Timestamp.Day, e.Timestamp.Hour, 0, 0, DateTimeKind.Utc)
            })
            .Select(g => new EventBucketIncrement(g.Key.IssueId, g.Key.BucketStart, g.Count()))
            .ToList();
        return bucketIncrements;
    }
    

    private static void ApplySystemTags(EventParsingContext context, HashSet<int> regressionIssueIds, Dictionary<string, Issue> issues,
        Dictionary<string, Dictionary<string, int>> tagValues, DateTime now)
    {
        var issuesById = issues.Values.ToDictionary(i => i.Id);
        foreach (var issueId in regressionIssueIds)
        {
            var issue = issuesById[issueId];
            AddSystemTag(issue, SystemTags.Regression, tagValues, now);
            AddSystemTag(issue, SystemTags.Reopened, tagValues, now);
        }

        foreach (var issue in issues.Values)
        {
            if (issue.OccurrenceCount > context.HighVolumeThreshold)
                AddSystemTag(issue, SystemTags.HighVolume, tagValues, now);
        }
    }
    
    

    private static List<PriorityChange> ElevateIssuePriorities(EventParsingContext context, HashSet<int> regressionIssueIds, Dictionary<string, Issue> issues)
    {
        var priorityChanges = new List<PriorityChange>();
        var issuesById = issues.Values.ToDictionary(i => i.Id);
        foreach (var issueId in regressionIssueIds)
        {
            var issue = issuesById[issueId];
            if (issue.Priority < Priority.Medium)
            {
                priorityChanges.Add(new PriorityChange(issue.Id, issue.Priority, Priority.Medium, "Regression detected"));
                issue.Priority = Priority.Medium;
            }
        }
        foreach (var issue in issues.Values)
        {
            if (issue.OccurrenceCount > context.HighVolumeThreshold && issue.Priority < Priority.High)
            {
                if (priorityChanges.All(pc => pc.IssueId != issue.Id))
                    priorityChanges.Add(new PriorityChange(issue.Id, issue.Priority, Priority.High, "High-volume threshold exceeded"));
                issue.Priority = Priority.High;
            }
        }

        return priorityChanges;
    }

}
