using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Application.Models;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.MergeSets;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Extensions;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Persistence;

internal class IssueService(
    SigilDbContext dbContext,
    IEventRanker eventRanker,
    IDateTime dateTime,
    IIssueCache issueCache,
    IIssueActivityLogger activityService,
    IEventFilterService eventFilterService,
    IssueIgnoreLimits ignoreLimits) : IIssueService, IIssueIngestionService
{
    public async Task<List<Issue>> BulkGetOrCreateIssuesAsync(Project project, IEnumerable<IGrouping<string, ParsedEvent>> eventsByFingerprint)
    {
        List<IGrouping<string, ParsedEvent>> groupings = eventsByFingerprint.ToList();

        var (results, misses) = issueCache.TryGetMany(groupings, 
            g => issueCache.TryGet(project.Id, g.Key, out Issue? cached) ? cached : null);
        
        dbContext.AttachRange(results);

        if (misses.Count > 0)
        {
            List<string> missFingerprints = misses.Select(g => g.Key).ToList();

            List<Issue> fromDb = await dbContext.Issues
                .AsTracking()
                .Include(i => i.Tags)
                .Where(i => i.ProjectId == project.Id && missFingerprints.Contains(i.Fingerprint))
                .ToListAsync();

            List<string> existingFingerprints = fromDb.Select(i => i.Fingerprint).ToList();
            List<string> newFingerprints = missFingerprints.Except(existingFingerprints).ToList();

            if (newFingerprints.Any())
            {
                var newIssues = new List<Issue>();
                foreach (var fingerprint in newFingerprints)
                {
                    var eventsForFingerprint = misses.First(g => g.Key == fingerprint);
                    var representativeEvent = eventRanker.GetMostRelevantEvent(eventsForFingerprint);

                    newIssues.Add(new Issue
                    {
                        ProjectId = project.Id,
                        Title = representativeEvent.NormalizedMessage?.Truncate(8192),
                        ExceptionType = representativeEvent.ExceptionType,
                        Level = representativeEvent.Level,
                        Priority = Priority.Low,
                        Status = IssueStatus.Open,
                        Fingerprint = fingerprint,
                        FirstSeen = representativeEvent.Timestamp,
                        LastSeen = representativeEvent.Timestamp,
                        OccurrenceCount = 0,
                        Culprit = representativeEvent.Culprit?.Truncate(8192),
                    });
                }
                
                newIssues.ForEach(i => i.Activities.Add(new IssueActivity { Action = IssueActivityAction.Created, Timestamp = dateTime.UtcNow, Issue = i }));

                dbContext.Issues.AddRange(newIssues);
                await dbContext.SaveChangesAsync();
                fromDb.AddRange(newIssues);
            }

            foreach (Issue issue in fromDb)
                issueCache.Set(issue);

            results.AddRange(fromDb);
        }

        return results;
    }

    public async Task CompleteReopeningAsync(IReadOnlyCollection<Issue> reopened)
    {
        var ids = reopened.Select(i => i.Id).ToHashSet();
        foreach (var source in reopened.Where(i => i.MergeSetId.HasValue).DistinctBy(i => i.MergeSetId))
        {
            var siblings = dbContext.Issues.Where(i => i.MergeSetId == source.MergeSetId && i.Id != source.Id && i.Status != IssueStatus.Open);
            ids.UnionWith(await siblings.Select(i => i.Id).ToListAsync());
            await siblings.ExecuteUpdateAsync(s => s.CopyStatus(source));
        }

        await activityService.LogActivitiesAsync(
            ids.Select(id => new IssueActivityEntry(id, IssueActivityAction.Unresolved, "It happened again after it was resolved.")).ToList());

        // The cache may hold merged issues that are still resolved there
        if (ids.Count > reopened.Count)
            issueCache.InvalidateAll();
    }

    public async Task<Issue?> GetIssueByIdAsync(int issueId, bool includeTags = false, bool includeEvents = false)
    {
        IQueryable<Issue> query = dbContext.Issues;

        if (includeTags)
        {
            query = query
                .Include(i => i.SuggestedEvent!.Release)
                .Include(i => i.Tags)
                    .ThenInclude(it => it.TagValue)
                    .ThenInclude(tv => tv!.TagKey)
                .Include(i => i.MergeSet);
        }

        if (includeEvents)
        {
            query = query.Include(i => i.Events.OrderByDescending(e => e.Timestamp).Take(10));
        }

        return await query
            .Include(i => i.ResolvedBy)
            .FirstOrDefaultAsync(i => i.Id == issueId);
    }

    private const int MaxDateRangeDays = 365;

    public async Task<(List<Issue> Items, int TotalCount)> GetIssuesAsync(int projectId, IssueQueryParams query)
    {
        var criteria = IssueSearchParser.ParseCriteria(query.Search);
        var q = FilterIssues(projectId, query, criteria);

        int totalCount = await q.CountAsync();

        if (!string.IsNullOrEmpty(criteria.FreeText))
        {
            q = q.OrderByRelevance(criteria.FreeText);
        }
        else
        {
            q = query.SortBy switch
            {
                IssueSortBy.FirstSeen => query.SortDescending
                    ? q.OrderByDescending(i => i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen)
                    : q.OrderBy(i => i.MergeSet != null ? i.MergeSet.FirstSeen : i.FirstSeen),
                IssueSortBy.OccurrenceCount => query.SortDescending
                    ? q.OrderByDescending(i => i.MergeSet != null ? i.MergeSet.OccurrenceCount : i.OccurrenceCount)
                    : q.OrderBy(i => i.MergeSet != null ? i.MergeSet.OccurrenceCount : i.OccurrenceCount),
                IssueSortBy.Priority => query.SortDescending
                    ? q.OrderByDescending(i => i.Priority)
                    : q.OrderBy(i => i.Priority),
                IssueSortBy.Level => query.SortDescending
                    ? q.OrderByDescending(i => i.Level)
                    : q.OrderBy(i => i.Level),
                _ => query.SortDescending
                    ? q.OrderByDescending(i => i.MergeSet != null ? i.MergeSet.LastSeen : i.LastSeen)
                    : q.OrderBy(i => i.MergeSet != null ? i.MergeSet.LastSeen : i.LastSeen),
            };
        }

        var items = await q
            .Include(i => i.MergeSet)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<IssueStatusCounts> GetStatusCountsAsync(int projectId, IssueQueryParams query)
    {
        var criteria = IssueSearchParser.ParseCriteria(query.Search);

        var counts = await FilterIssues(projectId, query with { Status = null }, criteria)
            .GroupBy(i => i.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count);

        return new IssueStatusCounts(counts);
    }

    public async Task<IssueListChanges> GetChangesAsync(int projectId, IssueQueryParams query, DateTime? since)
    {
        var criteria = IssueSearchParser.ParseCriteria(query.Search);

        // An event moves LastSeen, while a status change only moves LastChangedAt
        var changedAt = FilterIssues(projectId, query, criteria)
            .Select(i => new { LastSeen = i.MergeSet != null ? i.MergeSet.LastSeen : i.LastSeen, i.LastChangedAt })
            .Select(i => i.LastSeen > i.LastChangedAt ? i.LastSeen : i.LastChangedAt);

        var latest = await changedAt.MaxAsync(at => (DateTime?)at);
        var updated = since is { } instant ? await changedAt.CountAsync(at => at > instant) : 0;

        return new IssueListChanges(latest, updated);
    }

    public async Task<Dictionary<int, int>> GetAffectedUserCountsAsync(int projectId, List<int> issueIds)
    {
        if (issueIds.Count == 0) return [];

        // Pairs of a listed issue and an issue whose events count for it: itself, or every member of the set it leads
        var sources =
            from listed in dbContext.Issues
            where listed.ProjectId == projectId && issueIds.Contains(listed.Id)
            from source in dbContext.Issues
            where source.Id == listed.Id ||
                  (listed.MergeSetId != null && listed.MergeSet!.PrimaryIssueId == listed.Id && source.MergeSetId == listed.MergeSetId)
            select new { ListedId = listed.Id, SourceId = source.Id };

        return await sources
            .Join(dbContext.Events.Where(e => e.UserId != null), s => s.SourceId, e => e.IssueId, (s, e) => new { s.ListedId, e.UserId })
            .GroupBy(x => x.ListedId)
            .Select(g => new { IssueId = g.Key, Count = g.Select(x => x.UserId).Distinct().Count() })
            .ToDictionaryAsync(x => x.IssueId, x => x.Count);
    }

    private IQueryable<Issue> FilterIssues(int projectId, IssueQueryParams query, IssueSearchCriteria criteria)
    {
        ValidateDateRange(query);

        IQueryable<Issue> q = dbContext.Issues
            .Where(i => i.ProjectId == projectId)
            .Where(i => i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id);

        if (query.Status.HasValue)
            q = q.Where(i => i.Status == query.Status.Value);

        if (query.Priority.HasValue)
            q = q.Where(i => i.Priority == query.Priority.Value);

        if (query.Level.HasValue)
            q = q.Where(i => i.Level == query.Level.Value);

        if (query.BookmarkedByUserId.HasValue)
            q = q.Where(i => dbContext.UserIssueStates.Any(s => s.IssueId == i.Id && s.UserId == query.BookmarkedByUserId.Value && s.IsBookmarked));

        if (query.Since.HasValue)
            q = q.Where(i => i.LastSeen >= query.Since.Value.UtcDateTime);

        if (query.Until.HasValue)
            q = q.Where(i => i.LastSeen <= query.Until.Value.UtcDateTime);

        if (!string.IsNullOrEmpty(criteria.FreeText))
            q = q.MatchingText(criteria.FreeText);

        foreach (var (tagKey, tagValue) in criteria.TagFilters)
        {
            q = q.Where(i => i.Tags.Any(t => EF.Functions.ILike(t.TagValue!.TagKey!.Key, tagKey) && EF.Functions.ILike(t.TagValue.Value, tagValue)));
        }
        foreach (var release in criteria.Releases)
        {
            q = q.Where(i => i.Events.Any(e => e.Release != null && EF.Functions.ILike(e.Release!.RawName, release)));
        }
        if (criteria.Bookmarked)
        {
            q = query.BookmarkedByUserId is { } bookmarkUserId
                ? q.Where(i => dbContext.UserIssueStates.Any(s => s.IssueId == i.Id && s.UserId == bookmarkUserId && s.IsBookmarked))
                : q.Where(_ => false);
        }
        if (criteria.Unviewed)
        {
            q = query.ViewerUserId is { } viewerUserId
                ? q.Where(i => !dbContext.UserIssueStates.Any(s => s.IssueId == i.Id && s.UserId == viewerUserId && s.LastViewedAt >= i.LastChangedAt))
                : q.Where(_ => false);
        }

        return q;
    }

    private static void ValidateDateRange(IssueQueryParams query)
    {
        if (query.Since is not { } since || query.Until is not { } until)
            return;

        if (since > until)
            throw new ArgumentException("Since must be the same instant as or earlier than Until.", nameof(query));

        if (until - since > TimeSpan.FromDays(MaxDateRangeDays))
            throw new ArgumentException($"The date range cannot span more than {MaxDateRangeDays} days.", nameof(query));
    }

    public async Task<Issue> UpdateIssueStatusAsync(int issueId, IssueStatus status, Guid? userId = null, bool ignoreFutureEvents = false, IgnoreUntil? ignoreUntil = null)
    {
        ValidateIgnoreUntil(ignoreUntil, status, ignoreFutureEvents);

        var issue = await dbContext.Issues.AsTracking().FirstAsync(i => i.Id == issueId);

        int? releaseId = status == IssueStatus.ResolvedInFuture
            ? await GetLatestReleaseIdAsync(issue.ProjectId)
            : null;

        await ApplyStatusAsync(issue, status, userId, ignoreFutureEvents, releaseId, ignoreUntil);

        await dbContext.SaveChangesAsync();

        await PropagateStatusToMergeSiblingsAsync([issue]);

        // Log activity
        if (userId.HasValue)
            await activityService.LogActivityAsync(issueId, StatusActivityAction(status), userId.Value, IgnoreMessage(ignoreUntil));

        issueCache.InvalidateAll();
        return issue;
    }

    public async Task<int> BulkUpdateIssuesAsync(int projectId, BulkIssueActionRequest request, Guid userId)
    {
        var ids = request.IssueIds.Distinct().ToList();
        if (ids.Count == 0)
            throw new InvalidOperationException("No issue IDs provided.");
        if (ids.Count > BulkIssueActionRequest.MaxIssues)
            throw new InvalidOperationException($"At most {BulkIssueActionRequest.MaxIssues} issues can be changed at once.");

        var actions = CountRequestedActions(request);
        if (actions == 0)
            throw new InvalidOperationException("No action was requested.");
        if (actions > 1)
            throw new InvalidOperationException("Only one action can be applied to a batch.");

        var issues = await dbContext.Issues.AsTracking()
            .Where(i => ids.Contains(i.Id) && i.ProjectId == projectId)
            .ToListAsync();

        if (issues.Count != ids.Count)
            throw new InvalidOperationException("One or more issues not found in this project.");

        if (request.Status is { } status)
            return await BulkSetStatusAsync(issues, projectId, status, request.IgnoreFutureEvents, request.IgnoreUntil, userId);

        if (request.Priority is { } priority)
        {
            foreach (var issue in issues)
                await UpdateIssuePriorityAsync(issue.Id, priority, userId);
            return issues.Count;
        }

        return await BulkSetBookmarkAsync(issues, request.Bookmarked!.Value, userId);
    }

    private async Task<int> BulkSetStatusAsync(List<Issue> issues, int projectId, IssueStatus status, bool ignoreFutureEvents, IgnoreUntil? ignoreUntil, Guid userId)
    {
        ValidateIgnoreUntil(ignoreUntil, status, ignoreFutureEvents);

        int? releaseId = status == IssueStatus.ResolvedInFuture
            ? await GetLatestReleaseIdAsync(projectId)
            : null;

        foreach (var issue in issues)
            await ApplyStatusAsync(issue, status, userId, ignoreFutureEvents, releaseId, ignoreUntil);

        await dbContext.SaveChangesAsync();

        await PropagateStatusToMergeSiblingsAsync(issues);

        var action = StatusActivityAction(status);
        await activityService.LogActivitiesAsync(
            issues.Select(issue => new IssueActivityEntry(issue.Id, action, IgnoreMessage(ignoreUntil))).ToList(), userId);

        issueCache.InvalidateAll();
        return issues.Count;
    }

    private async Task<int> BulkSetBookmarkAsync(List<Issue> issues, bool bookmarked, Guid userId)
    {
        var ids = issues.Select(issue => issue.Id).ToList();
        var states = await dbContext.UserIssueStates.AsTracking()
            .Where(state => state.UserId == userId && ids.Contains(state.IssueId))
            .ToListAsync();

        foreach (var issue in issues)
        {
            var state = states.FirstOrDefault(candidate => candidate.IssueId == issue.Id);
            if (state is null)
            {
                state = new UserIssueState { UserId = userId, IssueId = issue.Id };
                dbContext.UserIssueStates.Add(state);
                states.Add(state);
            }

            state.IsBookmarked = bookmarked;
            state.BookmarkedAt = bookmarked ? dateTime.UtcNow : null;
        }

        await dbContext.SaveChangesAsync();

        if (bookmarked)
            await activityService.LogActivitiesAsync(
                issues.Select(issue => new IssueActivityEntry(issue.Id, IssueActivityAction.Bookmarked)).ToList(), userId);

        issueCache.InvalidateAll();
        return issues.Count;
    }

    private async Task ApplyStatusAsync(Issue issue, IssueStatus status, Guid? userId, bool ignoreFutureEvents, int? resolvedInReleaseId, IgnoreUntil? ignoreUntil)
    {
        issue.Status = status;
        issue.CameBackAt = null;
        issue.ClearIgnore();
        if (status == IssueStatus.Ignored)
        {
            issue.IgnoredAt = dateTime.UtcNow;
            issue.IgnoredUntil = ignoreUntil?.Time?.ToUniversalTime();
            issue.IgnoredUntilEvents = ignoreUntil?.Events;
            issue.IgnoredUntilUsers = ignoreUntil?.Users;
            issue.IgnoredUntilDailyEvents = ignoreUntil is { Escalates: true } ? await ignoreLimits.GetEscalationThresholdAsync(issue) : null;
        }

        if (status == IssueStatus.Resolved)
        {
            issue.ResolvedAt = dateTime.UtcNow;
            issue.ResolvedById = userId;
            issue.ResolvedInReleaseId = null;
        }
        else if (status == IssueStatus.ResolvedInFuture)
        {
            issue.ResolvedAt = dateTime.UtcNow;
            issue.ResolvedById = userId;
            issue.ResolvedInReleaseId = resolvedInReleaseId;
        }
        else if (status == IssueStatus.Open)
        {
            issue.ResolvedAt = null;
            issue.ResolvedById = null;
            issue.ResolvedInReleaseId = null;
        }

        // An open issue receives its events again, and one that opens by itself has to see them
        if ((status == IssueStatus.Open || ignoreUntil is not null) && issue.IgnoreFilterId.HasValue)
        {
            await eventFilterService.DeleteFilterAsync(issue.ProjectId, issue.IgnoreFilterId.Value);
            issue.IgnoreFilterId = null;
        }

        // Create fingerprint filter when ignoring with "ignore future events"
        if (status == IssueStatus.Ignored && ignoreFutureEvents && !issue.IgnoreFilterId.HasValue)
        {
            var filter = await eventFilterService.CreateFilterAsync(issue.ProjectId, new Application.Models.Filters.CreateFilterRequest(
                Field: "fingerprint",
                Operator: FilterOperator.Equals,
                Value: issue.Fingerprint,
                Action: FilterAction.Reject,
                Description: $"Auto-created when issue #{issue.Id} was ignored"));
            issue.IgnoreFilterId = filter.Id;
        }
    }

    /// <summary>Gives the issues merged with <paramref name="issues"/> the same status.</summary>
    private async Task PropagateStatusToMergeSiblingsAsync(List<Issue> issues)
    {
        var batchIds = issues.Select(issue => issue.Id).ToList();
        foreach (var source in issues.Where(issue => issue.MergeSetId.HasValue).DistinctBy(issue => issue.MergeSetId))
        {
            await dbContext.Issues
                .Where(i => i.MergeSetId == source.MergeSetId && !batchIds.Contains(i.Id))
                .ExecuteUpdateAsync(s => s.CopyStatus(source));
        }
    }

    private void ValidateIgnoreUntil(IgnoreUntil? ignoreUntil, IssueStatus status, bool ignoreFutureEvents)
    {
        if (ignoreUntil is null) return;

        if (status != IssueStatus.Ignored)
            throw new InvalidOperationException("Only an ignored issue can be ignored until something happens.");
        if (ignoreFutureEvents)
            throw new InvalidOperationException("New events cannot be rejected while an issue waits to open again.");
        if (ignoreUntil.Problem(dateTime.UtcNow) is { } problem)
            throw new InvalidOperationException(problem);
    }

    /// <summary>Tells in the activity log until when an issue is ignored.</summary>
    private static string? IgnoreMessage(IgnoreUntil? ignoreUntil) =>
        ignoreUntil?.Describe() is { } text ? $"{char.ToUpperInvariant(text[0])}{text[1..]}." : null;

    private async Task<int?> GetLatestReleaseIdAsync(int projectId) =>
        await dbContext.Releases
            .Where(r => r.ProjectId == projectId && !r.AwaitsFirstEvent)
            .OrderByDescending(r => r.FirstSeenAt)
            .Select(r => (int?)r.Id)
            .FirstOrDefaultAsync();

    private static int CountRequestedActions(BulkIssueActionRequest request)
    {
        var count = 0;
        if (request.Status.HasValue) count++;
        if (request.Bookmarked.HasValue) count++;
        if (request.Priority.HasValue) count++;
        return count;
    }

    private static IssueActivityAction StatusActivityAction(IssueStatus status) => status switch
    {
        IssueStatus.Resolved => IssueActivityAction.Resolved,
        IssueStatus.Ignored  => IssueActivityAction.Ignored,
        _                    => IssueActivityAction.Unresolved
    };

    public async Task<Issue> UpdateIssuePriorityAsync(int issueId, Priority priority, Guid? userId = null)
    {
        var issue = await dbContext.Issues.AsTracking().FirstAsync(i => i.Id == issueId);
        var oldPriority = issue.Priority;
        issue.Priority = priority;
        await dbContext.SaveChangesAsync();

        if (issue.MergeSetId.HasValue)
            await dbContext.Issues
                .Where(i => i.MergeSetId == issue.MergeSetId && i.Id != issueId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Priority, priority));

        if (oldPriority != priority)
            await activityService.LogActivityAsync(issueId, IssueActivityAction.PriorityChanged, userId,
                extra: new Dictionary<string, string>
                {
                    ["previous"] = oldPriority.ToString(),
                    ["new"] = priority.ToString(),
                });

        issueCache.InvalidateAll();
        return issue;
    }

    public async Task<bool> DeleteIssueAsync(int issueId)
    {
        var deleted = await dbContext.Issues.Where(i => i.Id == issueId).ExecuteDeleteAsync() > 0;
        if (deleted)
            issueCache.InvalidateAll();
        return deleted;
    }

    public async Task<PagedResponse<IssueSummary>> GetIssueSummariesAsync(int projectId, IssueQueryParams query)
    {
        var (items, totalCount) = await GetIssuesAsync(projectId, query);

        // Load member counts for merge sets via a separate query to avoid the Issue→MergeSet→Issues cycle
        var mergeSetIds = items
            .Where(i => i.MergeSetId.HasValue)
            .Select(i => i.MergeSetId!.Value)
            .Distinct()
            .ToList();

        var memberCounts = mergeSetIds.Count > 0
            ? await dbContext.Issues
                .Where(i => i.MergeSetId.HasValue && mergeSetIds.Contains(i.MergeSetId!.Value))
                .GroupBy(i => i.MergeSetId!.Value)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count)
            : new Dictionary<int, int>();

        var issueIds = items.Select(i => i.Id).ToList();
        Dictionary<int, HashSet<string>> systemTagsByIssue = [];
        if (issueIds.Count > 0)
        {
            var rows = await dbContext.IssueTags
                .Where(t => issueIds.Contains(t.IssueId) && t.TagValue!.TagKey!.Key.StartsWith(SystemTags.Prefix))
                .Select(t => new { t.IssueId, Key = t.TagValue!.TagKey!.Key })
                .ToListAsync();
            systemTagsByIssue = rows
                .GroupBy(r => r.IssueId)
                .ToDictionary(g => g.Key, g => g.Select(r => r.Key).ToHashSet());
        }

        Dictionary<int, DateTime?> lastViewedByIssue = [];
        if (query.ViewerUserId.HasValue && issueIds.Count > 0)
        {
            lastViewedByIssue = await dbContext.UserIssueStates
                .Where(s => s.UserId == query.ViewerUserId.Value && issueIds.Contains(s.IssueId))
                .ToDictionaryAsync(s => s.IssueId, s => s.LastViewedAt);
        }

        var contexts = await GetContextsAsync(items);

        var links = issueIds.Count > 0
            ? (await dbContext.ExternalIssueLinks
                .Where(l => issueIds.Contains(l.IssueId))
                .OrderBy(l => l.TrackerType)
                .Select(l => new ExternalIssueLinkResponse(l.Id, l.IssueId, l.TrackerType, l.ExternalId, l.ExternalUrl, l.ExternalStatus, l.CreatedAt, l.LastSyncedAt))
                .ToListAsync())
                .GroupBy(l => l.IssueId)
                .ToDictionary(g => g.Key, g => g.ToList())
            : [];

        var summaries = items.Select(i =>
        {
            var ms = i.MergeSet;
            systemTagsByIssue.TryGetValue(i.Id, out var stags);
            var lastSeen = ms?.LastSeen ?? i.LastSeen;
            var isUnviewed = query.ViewerUserId.HasValue &&
                             (!lastViewedByIssue.TryGetValue(i.Id, out var lv) || lv is null || lv < i.LastChangedAt);
            return new IssueSummary(
                i.Id, IssueTitle.Display(i.Title, i.SuggestedEventMessage), i.ExceptionType, LoggingFrames.DisplayCulprit(i.Culprit),
                i.Status, i.Priority,
                ms?.Level ?? i.Level,
                ms?.FirstSeen ?? i.FirstSeen,
                lastSeen,
                ms?.OccurrenceCount ?? i.OccurrenceCount,
                i.MergeSetId,
                i.MergeSetId.HasValue ? memberCounts.GetValueOrDefault(i.MergeSetId.Value, 0) : 0,
                stags,
                isUnviewed,
                contexts.GetValueOrDefault(i.Id),
                links.GetValueOrDefault(i.Id),
                i.GetIgnoreUntil());
        }).ToList();

        return new PagedResponse<IssueSummary>(summaries, totalCount, query.Page, query.PageSize);
    }

    private const string TransactionTag = "transaction";
    private const string EnvironmentTag = "environment";

    /// <summary>Circumstances of the issues that have no culprit to show, by their id.</summary>
    private async Task<Dictionary<int, IssueContext>> GetContextsAsync(List<Issue> issues)
    {
        var withoutCulprit = issues.Where(i => i.SuggestedEventId.HasValue && LoggingFrames.DisplayCulprit(i.Culprit) is null).ToList();
        if (withoutCulprit.Count == 0) return [];

        var eventIds = withoutCulprit.Select(i => i.SuggestedEventId!.Value).ToList();
        var rows = await dbContext.Events
            .Where(e => eventIds.Contains(e.Id))
            .Select(e => new
            {
                e.Id,
                e.Logger,
                Release = e.Release != null ? e.Release.RawName : null,
                Transaction = e.Tags.Where(t => t.TagKey!.Key == TransactionTag).Select(t => t.Value).FirstOrDefault(),
                Environment = e.Tags.Where(t => t.TagKey!.Key == EnvironmentTag).Select(t => t.Value).FirstOrDefault(),
            })
            .ToDictionaryAsync(e => e.Id, e => new IssueContext(e.Transaction, e.Logger, e.Release, e.Environment));

        return withoutCulprit
            .Where(i => rows.ContainsKey(i.SuggestedEventId!.Value))
            .ToDictionary(i => i.Id, i => rows[i.SuggestedEventId!.Value]);
    }

    public async Task<IssueDetailResponse?> GetIssueDetailAsync(int issueId)
    {
        var issue = await GetIssueByIdAsync(issueId, includeTags: true);
        if (issue is null) return null;

        var tagGroups = issue.Tags
            .Where(t => t.TagValue?.TagKey != null)
            .GroupBy(t => t.TagValue!.TagKey!.Key)
            .Select(g =>
            {
                int totalCount = g.Sum(t => t.OccurrenceCount);
                var values = g
                    .OrderByDescending(t => t.OccurrenceCount)
                    .Select(t => new IssueTagValue(t.TagValue!.Value, t.OccurrenceCount))
                    .ToList();
                return new IssueTagGroup(g.Key, values, totalCount);
            })
            .OrderBy(g => g.Key)
            .ToList();

        EventSummary? suggestedEvent = null;
        if (issue.SuggestedEvent is not null)
        {
            var e = issue.SuggestedEvent;
            suggestedEvent = new EventSummary(
                e.Id, e.EventId, e.Message, e.Level,
                e.Timestamp, e.Release?.RawName);
        }

        var releaseInfo = await dbContext.Events
            .Where(e => e.IssueId == issueId)
            .Where(e => e.Release != null)
            .Select(e => new { e.Timestamp, ReleaseName = e.Release!.RawName })
            .GroupBy(_ => 1)
            .Select(g => new IssueReleaseRange { FirstRelease = g.OrderBy(e => e.Timestamp).Select(e => e.ReleaseName).FirstOrDefault(), LastRelease = g.OrderByDescending(e => e.Timestamp).Select(e => e.ReleaseName).FirstOrDefault() })
            .FirstOrDefaultAsync();


        MergeSetResponse? mergeSetResponse = null;
        if (issue.MergeSet is not null)
        {
            var primaryIssueId = issue.MergeSet.PrimaryIssueId;
            var members = await dbContext.Issues
                .Where(mi => mi.MergeSetId == issue.MergeSet.Id)
                .Select(mi => new MergeSetMember(
                    mi.Id, IssueTitle.Display(mi.Title, mi.SuggestedEventMessage), mi.ExceptionType, mi.Fingerprint,
                    mi.OccurrenceCount, mi.FirstSeen, mi.LastSeen,
                    mi.Id == primaryIssueId))
                .ToListAsync();
            mergeSetResponse = new MergeSetResponse(
                issue.MergeSet.Id, primaryIssueId, members, issue.MergeSet.CreatedAt);
        }

        var externalLinks = await dbContext.ExternalIssueLinks
            .Where(l => l.IssueId == issueId)
            .Select(l => new ExternalIssueLinkResponse(l.Id, l.IssueId, l.TrackerType, l.ExternalId, l.ExternalUrl, l.ExternalStatus, l.CreatedAt, l.LastSyncedAt))
            .ToListAsync();

        return new IssueDetailResponse(
            issue.Id, issue.ProjectId, IssueTitle.Display(issue.Title, issue.SuggestedEventMessage), issue.ExceptionType, LoggingFrames.DisplayCulprit(issue.Culprit),
            issue.Fingerprint, issue.Status, issue.Priority, issue.MergeSet?.Level ?? issue.Level,
            issue.MergeSet?.FirstSeen ?? issue.FirstSeen, issue.MergeSet?.LastSeen ?? issue.LastSeen,
            issue.MergeSet?.OccurrenceCount ?? issue.OccurrenceCount,
            issue.ResolvedBy?.DisplayName, issue.ResolvedAt,
            tagGroups, suggestedEvent,
            releaseInfo?.FirstRelease, releaseInfo?.LastRelease,
            mergeSetResponse,
            externalLinks,
            IssueTitle.Pattern(issue.Title, issue.SuggestedEventMessage),
            issue.GetIgnoreUntil());
    }

    public async Task<List<IssueSummary>> GetSimilarIssuesAsync(int issueId)
    {
        var issue = await dbContext.Issues.FirstOrDefaultAsync(i => i.Id == issueId);
        if (issue is null) return [];

        // Issues that only have the logging library in common are not similar
        var culprit = LoggingFrames.DisplayCulprit(issue.Culprit) is null ? null : issue.Culprit;

        var q = dbContext.Issues.Where(i =>
            i.ProjectId == issue.ProjectId &&
            i.Id != issueId &&
            i.MergeSetId == null &&
            i.ExceptionType == issue.ExceptionType && (
                i.Title == issue.Title
                || (culprit != null && i.Culprit == culprit)
            )
        );

        var similar = await q
            .OrderByDescending(i => i.LastSeen)
            .Take(20)
            .ToListAsync();

        return similar.Select(i => new IssueSummary(
            i.Id, IssueTitle.Display(i.Title, i.SuggestedEventMessage), i.ExceptionType, LoggingFrames.DisplayCulprit(i.Culprit),
            i.Status, i.Priority, i.Level,
            i.FirstSeen, i.LastSeen, i.OccurrenceCount, IgnoredUntil: i.GetIgnoreUntil())).ToList();
    }

    public async Task<TimeSeries> GetHistogramAsync(int issueId, int days = 14, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        var (from, to) = HistogramWindow(days);
        var interval = TimeSeriesAggregator.IntervalFor(
            TimeSeriesAggregator.ResolveGranularity(granularity, to - from));

        var query = dbContext.EventBuckets
            .Where(b => b.IssueId == issueId && b.BucketStart >= from.UtcDateTime && b.BucketStart < to.UtcDateTime);

        var points = await EventBucketQuery
            .ReadAsync(query, interval);

        return TimeSeriesAggregator.Build(points, from, to, granularity);
    }

    public async Task<Dictionary<int, TimeSeries>> GetBulkHistogramsAsync(List<int> issueIds, int days = 14, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        if (issueIds.Count == 0) return [];
        var (from, to) = HistogramWindow(days);
        var interval = TimeSeriesAggregator.IntervalFor(
            TimeSeriesAggregator.ResolveGranularity(granularity, to - from));

        var query = dbContext.EventBuckets
            .Where(b => issueIds.Contains(b.IssueId) && b.BucketStart >= from.UtcDateTime && b.BucketStart < to.UtcDateTime);

        var raw = await EventBucketQuery
            .ReadBulkAsync(query, interval);

        return issueIds.ToDictionary(id => id, id =>
            TimeSeriesAggregator.Build(
                raw.TryGetValue(id, out var points) ? points : [],
                from, to, granularity));
    }

    /// <summary>
    /// Half-open UTC window covering the trailing <paramref name="days"/> calendar days, today included.
    /// A single day means the last 24 hours, so the window is not empty just after midnight.
    /// </summary>
    private (DateTimeOffset From, DateTimeOffset To) HistogramWindow(int days)
    {
        if (days != 1) return TimeSeriesWindow.CalendarDays(dateTime.UtcNow, days);

        var now = dateTime.UtcNow;
        var to = new DateTimeOffset(DateTime.SpecifyKind(now.Date, DateTimeKind.Utc).AddHours(now.Hour + 1), TimeSpan.Zero);
        return (to.AddDays(-1), to);
    }

    public async Task RecordPageViewAsync(Guid userId, int projectId, PageType pageType)
    {
        // An upsert, because the same page can be opened in several tabs at once
        var now = dateTime.UtcNow;
        await dbContext.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "UserPageViews" ("UserId", "ProjectId", "PageType", "LastViewedAt")
             VALUES ({userId}, {projectId}, {(int)pageType}, {now})
             ON CONFLICT ("UserId", "ProjectId", "PageType") DO UPDATE SET "LastViewedAt" = EXCLUDED."LastViewedAt"
             """);
    }

    internal class IssueReleaseRange
    {
        public string? FirstRelease { get; set; }
        public string? LastRelease { get; set; }
    }

}
