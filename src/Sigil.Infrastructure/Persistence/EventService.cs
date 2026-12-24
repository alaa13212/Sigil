using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Shared;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Extensions;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Parsing;
using Sigil.Infrastructure.Parsing.Models;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Persistence;

internal class EventService(SigilDbContext dbContext, ICompressionService compressionService, IDateTime dateTime, ISourceMapService sourceMapService, IProjectAccessService projectAccess) : IEventService, IEventIngestionService
{
    private static readonly JsonSerializerOptions SnakeCaseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public async Task<HashSet<string>> FindExistingEventIdsAsync(IEnumerable<string> eventIds)
    {
        var ids = eventIds.ToList();
        var existing = await dbContext.Events
            .Where(e => ids.Contains(e.EventId))
            .Select(e => e.EventId)
            .ToHashSetAsync();
        return existing;
    }

    public List<CapturedEvent> BulkCreateEventsEntities(IEnumerable<ParsedEvent> parsedEvents, Project project,
        Issue issue,
        Dictionary<string, Release> releases, Dictionary<string, EventUser> users,
        Dictionary<string, Dictionary<string, int>> tagValues)
    {
        List<CapturedEvent> capturedEvents = new List<CapturedEvent>();
        List<EventTag> eventTags = new List<EventTag>();
        foreach (var parsedEvent in parsedEvents)
        {
            var capturedEvent = new CapturedEvent
            {
                EventId = parsedEvent.EventId,
                Timestamp = parsedEvent.Timestamp,
                ReceivedAt = parsedEvent.ReceivedAt,
                ProcessedAt = dateTime.UtcNow,
                Message = parsedEvent.Message?.Truncate(8192),
                ExceptionType = parsedEvent.ExceptionType,
                Culprit = parsedEvent.Culprit?.Truncate(8192),
                Level = parsedEvent.Level,
                Logger = parsedEvent.Logger,
                Platform = parsedEvent.Platform,
                ReleaseId = parsedEvent.Release != null ? releases[parsedEvent.Release].Id : null,
                Extra = parsedEvent.Extra,
                ProjectId = project.Id,
                Issue = issue,
                UserId = parsedEvent.User != null ? users[parsedEvent.User.UniqueIdentifier!].UniqueIdentifier : null,
                StackFrames = MakeStackFrames(parsedEvent),
                RawCompressedJson = compressionService.CompressString(parsedEvent.RawJson),
            };

            capturedEvents.Add(capturedEvent);
            eventTags.AddRange(MakeTags(capturedEvent, parsedEvent.Tags, tagValues));
        }

        dbContext.Events.AddRange(capturedEvents);
        dbContext.EventTags.AddRange(eventTags);
        return capturedEvents;
    }

    public async Task<bool> SaveEventsAsync()
    {
        return await dbContext.SaveChangesAsync() > 0;
    }

    public async Task<CapturedEvent?> GetEventByIdAsync(long eventId, bool includeStackFrames = false, bool includeTags = false)
    {
        IQueryable<CapturedEvent> query = dbContext.Events;

        if (includeStackFrames)
            query = query.Include(e => e.StackFrames);

        if (includeTags)
            query = query.Include(e => e.Tags).ThenInclude(tv => tv.TagKey);

        return await query
            .Include(e => e.User)
            .Include(e => e.Release)
            .FirstOrDefaultAsync(e => e.Id == eventId);
    }

    public async Task<(List<CapturedEvent> Items, int TotalCount)> GetEventsForIssueAsync(int issueId, EventQueryParams query)
    {
        return await QueryEventsAsync(dbContext.Events.Where(e => e.IssueId == issueId), query);
    }

    public async Task<PagedResponse<EventSummary>> SearchEventsAsync(int projectId, EventQueryParams query)
    {
        return await QueryEventSummariesAsync(dbContext.Events.Where(e => e.ProjectId == projectId), query);
    }

    public async Task<TimeSeries> GetProjectEventSeriesAsync(int projectId, int days = 7, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        var (from, to) = TimeSeriesWindow.Trailing(dateTime.UtcNow, days);
        var interval = TimeSeriesAggregator.IntervalFor(
            TimeSeriesAggregator.ResolveGranularity(granularity, to - from));

        var query = dbContext.EventBuckets
            .Where(b => b.Issue!.ProjectId == projectId
                     && b.BucketStart >= from.UtcDateTime
                     && b.BucketStart < to.UtcDateTime);

        var points = await EventBucketQuery.ReadAsync(query, interval);

        return TimeSeriesAggregator.Build(points, from, to, granularity);
    }

    public Task<TimeSeries> GetProjectEventSeriesAsync(int projectId, DateRange range, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto) =>
        ReadSeriesAsync(dbContext.EventBuckets.Where(b => b.Issue!.ProjectId == projectId), range, granularity);

    public async Task<TimeSeries> GetIssueEventSeriesAsync(int issueId, DateRange range, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        var visible = await projectAccess.GetVisibleProjectIdsAsync();
        return await ReadSeriesAsync(
            dbContext.EventBuckets.Where(b => b.IssueId == issueId && visible.Contains(b.Issue!.ProjectId)), range, granularity);
    }

    /// <summary>Bars a chart can hold. A narrower bucket width than that allows is replaced by the automatic one.</summary>
    private const int MaxSeriesPoints = 24 * 90;

    private async Task<TimeSeries> ReadSeriesAsync(IQueryable<EventBucket> buckets, DateRange range, TimeSeriesGranularity granularity)
    {
        ValidateDateRange(range.Since, range.Until);

        var now = new DateTimeOffset(DateTime.SpecifyKind(dateTime.UtcNow, DateTimeKind.Utc), TimeSpan.Zero);
        var to = range.Until is { } until && until < now ? until : now;
        var from = range.Since ?? await FirstBucketAsync(buckets, to);
        if (from > to) return TimeSeries.Empty;

        var resolved = TimeSeriesAggregator.ResolveGranularity(granularity, to - from);

        // Buckets are stored per hour, so the one the range starts in is counted whole
        from = TimeSeriesAggregator.AlignTo(from, TimeSeriesGranularity.Hour);

        if ((to - from) / TimeSeriesAggregator.IntervalFor(resolved) > MaxSeriesPoints)
            resolved = TimeSeriesAggregator.ResolveGranularity(TimeSeriesGranularity.Auto, to - from);

        var fromUtc = from.UtcDateTime;
        var toUtc = to.UtcDateTime;
        var points = await EventBucketQuery.ReadAsync(
            buckets.Where(b => b.BucketStart >= fromUtc && b.BucketStart <= toUtc), TimeSeriesAggregator.IntervalFor(resolved));

        return TimeSeriesAggregator.Build(points, from, to, resolved);
    }

    /// <summary>Start of an open range: the first event, but between a day and a year before <paramref name="to"/>.</summary>
    private static async Task<DateTimeOffset> FirstBucketAsync(IQueryable<EventBucket> buckets, DateTimeOffset to)
    {
        var toUtc = to.UtcDateTime;
        var first = await buckets.Where(b => b.BucketStart <= toUtc).MinAsync(b => (DateTime?)b.BucketStart);
        var latest = to.AddDays(-1);
        var earliest = to.AddDays(-MaxDateRangeDays);
        if (first is null) return latest;

        var start = new DateTimeOffset(DateTime.SpecifyKind(first.Value, DateTimeKind.Utc), TimeSpan.Zero);
        return start > latest ? latest : start < earliest ? earliest : start;
    }

    public async Task<TimeSeries> GetDashboardEventSeriesAsync(int days = 7, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        var visible = await projectAccess.GetVisibleProjectIdsAsync();
        if (visible.Count == 0) return TimeSeries.Empty;

        var (from, to) = TimeSeriesWindow.Trailing(dateTime.UtcNow, days);
        var interval = TimeSeriesAggregator.IntervalFor(
            TimeSeriesAggregator.ResolveGranularity(granularity, to - from));

        var query = dbContext.EventBuckets
            .Where(b => visible.Contains(b.Issue!.ProjectId)
                     && b.BucketStart >= from.UtcDateTime
                     && b.BucketStart < to.UtcDateTime);

        var points = await EventBucketQuery.ReadAsync(query, interval);

        return TimeSeriesAggregator.Build(points, from, to, granularity);
    }

    public async Task<Dictionary<int, TimeSeries>> GetBulkProjectEventSeriesAsync(int days = 7, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        var visible = await projectAccess.GetVisibleProjectIdsAsync();
        if (visible.Count == 0) return [];

        var (from, to) = TimeSeriesWindow.Trailing(dateTime.UtcNow, days);
        var interval = TimeSeriesAggregator.IntervalFor(
            TimeSeriesAggregator.ResolveGranularity(granularity, to - from));

        var query = dbContext.EventBuckets
            .Where(b => visible.Contains(b.Issue!.ProjectId)
                     && b.BucketStart >= from.UtcDateTime
                     && b.BucketStart < to.UtcDateTime);

        var buckets = await EventBucketQuery.ReadProjectBucketsAsync(query, interval);

        return visible.ToDictionary(
            id => id,
            id => TimeSeriesAggregator.Build(buckets.GetValueOrDefault(id) ?? [], from, to, granularity));
    }

    private async Task<(List<CapturedEvent> Items, int TotalCount)> QueryEventsAsync(
        IQueryable<CapturedEvent> source, EventQueryParams query)
    {
        var filtered = ApplyFilters(source, query);
        int totalCount = await filtered.CountAsync();

        var items = await ApplyOrder(filtered, query)
            .Include(e => e.Release)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    private async Task<PagedResponse<EventSummary>> QueryEventSummariesAsync(
        IQueryable<CapturedEvent> source, EventQueryParams query, bool withTraits = false)
    {
        var filtered = ApplyFilters(source, query);
        int totalCount = await filtered.CountAsync();

        IQueryable<CapturedEvent> ordered = ApplyOrder(filtered, query).Include(e => e.Release);
        if (withTraits)
            ordered = ordered.Include(e => e.User).Include(e => e.Tags.Where(t => t.TagKey!.Key == EnvironmentTag));

        var items = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        var summaries = items.Select(e => new EventSummary(
            e.Id, e.EventId, e.Message, e.Level, e.Timestamp, e.Release?.RawName,
            e.ExceptionType, e.Culprit, e.Logger, e.Platform, e.IssueId,
            withTraits ? ReadTraits(e) : null)).ToList();

        return new PagedResponse<EventSummary>(summaries, totalCount, query.Page, query.PageSize);
    }

    private const string EnvironmentTag = "environment";

    private EventTraits ReadTraits(CapturedEvent e)
    {
        var user = new[] { e.User?.Email, e.User?.Username, e.User?.Identifier, e.User?.IpAddress }.FirstOrDefault(v => !string.IsNullOrEmpty(v));
        return ReadPayloadTraits(e.RawCompressedJson) with { User = user, Environment = e.Tags.FirstOrDefault()?.Value };
    }

    private EventTraits ReadPayloadTraits(byte[]? compressed)
    {
        var none = new EventTraits(null, null, null, null);
        if (compressed is not { Length: > 0 }) return none;

        try
        {
            using var doc = JsonDocument.Parse(compressionService.DecompressToString(compressed));
            return EventPayloadReader.ReadTraits(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            return none; // the row is still worth listing
        }
    }

    private const int MaxDateRangeDays = 365;

    private static IQueryable<CapturedEvent> ApplyFilters(IQueryable<CapturedEvent> source, EventQueryParams query)
    {
        ValidateDateRange(query.Since, query.Until);

        var q = source;

        if (!string.IsNullOrWhiteSpace(query.EventId))
        {
            var eventId = query.EventId.Trim();
            q = q.Where(e => e.EventId == eventId);
        }

        if (query.Since.HasValue)
            q = q.Where(e => e.Timestamp >= query.Since.Value.UtcDateTime);

        if (query.Until.HasValue)
            q = q.Where(e => e.Timestamp <= query.Until.Value.UtcDateTime);

        if (query.Level.HasValue)
            q = q.Where(e => e.Level == query.Level.Value);

        if (query.ReleaseId.HasValue)
            q = q.Where(e => e.ReleaseId == query.ReleaseId.Value);

        if (!string.IsNullOrWhiteSpace(query.Logger))
        {
            var logger = query.Logger.Trim();
            q = q.Where(e => e.Logger != null && EF.Functions.ILike(e.Logger, logger));
        }

        if (query.Platform.HasValue)
            q = q.Where(e => e.Platform == query.Platform.Value);

        if (!string.IsNullOrWhiteSpace(query.UserId))
        {
            var userId = query.UserId.Trim();
            q = q.Where(e => e.UserId == userId);
        }

        var (freeText, tagFilters) = IssueSearchParser.Parse(query.Search);

        // An exact event id identifies the row on its own, so the free text is not applied on top of it.
        if (string.IsNullOrWhiteSpace(query.EventId) && !string.IsNullOrWhiteSpace(freeText))
        {
            foreach (var term in freeText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var pattern = $"%{Escape(term)}%";
                q = q.Where(e =>
                    (e.Message != null && EF.Functions.ILike(e.Message, pattern, SearchService.LikeEscape)) ||
                    (e.ExceptionType != null && EF.Functions.ILike(e.ExceptionType, pattern, SearchService.LikeEscape)) ||
                    (e.Culprit != null && EF.Functions.ILike(e.Culprit, pattern, SearchService.LikeEscape)));
            }
        }

        foreach (var (tagKey, tagValue) in tagFilters)
        {
            q = q.Where(e => e.Tags.Any(t =>
                EF.Functions.ILike(t.TagKey!.Key, tagKey) && EF.Functions.ILike(t.Value, tagValue)));
        }

        return q;
    }

    private static IQueryable<CapturedEvent> ApplyOrder(IQueryable<CapturedEvent> q, EventQueryParams query) =>
        query.SortBy switch
        {
            EventSortBy.Level => query.SortDescending
                ? q.OrderByDescending(e => e.Level).ThenByDescending(e => e.Timestamp).ThenByDescending(e => e.Id)
                : q.OrderBy(e => e.Level).ThenBy(e => e.Timestamp).ThenBy(e => e.Id),
            EventSortBy.EventId => query.SortDescending
                ? q.OrderByDescending(e => e.EventId).ThenByDescending(e => e.Id)
                : q.OrderBy(e => e.EventId).ThenBy(e => e.Id),
            _ => query.SortDescending
                ? q.OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id)
                : q.OrderBy(e => e.Timestamp).ThenBy(e => e.Id),
        };

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static void ValidateDateRange(DateTimeOffset? rangeStart, DateTimeOffset? rangeEnd)
    {
        if (rangeStart is not { } since || rangeEnd is not { } until)
            return;

        if (since > until)
            throw new ArgumentException("Since must be the same instant as or earlier than Until.");

        if (until - since > TimeSpan.FromDays(MaxDateRangeDays))
            throw new ArgumentException($"The date range cannot span more than {MaxDateRangeDays} days.");
    }

    public async Task<byte[]?> GetRawEventJsonAsync(long eventId)
    {
        var compressed = await dbContext.Events
            .Where(e => e.Id == eventId)
            .Select(e => e.RawCompressedJson)
            .FirstOrDefaultAsync();

        if (compressed is null)
            return null;

        var json = compressionService.DecompressToString(compressed);
        return Encoding.UTF8.GetBytes(json);
    }

    public async Task<string?> GetEventMarkdownAsync(long eventId)
    {
        var evt = await GetEventDetailAsync(eventId);
        if (evt is null) return null;

        var breadcrumbs = await GetBreadcrumbsAsync(eventId);

        var sb = new StringBuilder();

        sb.AppendLine($"# Event {evt.Id}");
        sb.AppendLine();
        sb.AppendLine($"**Level:** {evt.Level}  ");
        sb.AppendLine($"**Timestamp:** {evt.Timestamp:yyyy-MM-dd HH:mm:ss} UTC  ");
        sb.AppendLine($"**Platform:** {evt.Platform}  ");
        if (!string.IsNullOrEmpty(evt.Release))
            sb.AppendLine($"**Release:** {evt.Release}  ");
        if (!string.IsNullOrEmpty(evt.Environment))
            sb.AppendLine($"**Environment:** {evt.Environment}  ");
        if (!string.IsNullOrEmpty(evt.EventId))
            sb.AppendLine($"**Event ID:** `{evt.EventId}`  ");
        if (evt.Request is { Url: not null } request)
            sb.AppendLine($"**Request:** `{$"{request.Method} {request.Url}".Trim()}`  ");

        sb.AppendLine();
        sb.AppendLine("## Exception");
        sb.AppendLine();
        if (!string.IsNullOrEmpty(evt.ExceptionType))
            sb.AppendLine($"**Type:** `{evt.ExceptionType}`  ");
        if (!string.IsNullOrEmpty(evt.Culprit))
            sb.AppendLine($"**Culprit:** `{evt.Culprit}`  ");
        if (!string.IsNullOrEmpty(evt.Message))
        {
            sb.AppendLine();
            sb.AppendLine("```");
            sb.AppendLine(evt.Message);
            sb.AppendLine("```");
        }
        else if (evt.ExceptionType is null)
        {
            sb.AppendLine("_No message_");
        }

        if (evt.StackFrames.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Stack Trace");
            sb.AppendLine();
            sb.AppendLine("```");
            foreach (var frame in evt.StackFrames)
            {
                var location = frame.Filename is not null
                    ? $" in {frame.Filename}{(frame.LineNumber.HasValue ? $":{frame.LineNumber}" : "")}"
                    : "";
                var inApp = frame.InApp ? "" : " [external]";
                sb.AppendLine($"  at {frame.Function ?? "?"}{location}{inApp}");
            }
            sb.AppendLine("```");
        }

        if (evt.Exceptions is { Count: > 1 })
        {
            var others = evt.Exceptions.Where(e => !e.IsPrimary).ToList();
            if (others.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## Additional Exceptions");
                foreach (var ex in others)
                {
                    sb.AppendLine();
                    sb.AppendLine($"### {ex.Type ?? "Unknown"}: {ex.Value ?? ""}");
                    if (ex.StackFrames.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("```");
                        foreach (var frame in ex.StackFrames)
                        {
                            var location = frame.Filename is not null
                                ? $" in {frame.Filename}{(frame.LineNumber.HasValue ? $":{frame.LineNumber}" : "")}"
                                : "";
                            var inApp = frame.InApp ? "" : " [external]";
                            sb.AppendLine($"  at {frame.Function ?? "?"}{location}{inApp}");
                        }
                        sb.AppendLine("```");
                    }
                }
            }
        }

        if (evt.User is not null)
        {
            sb.AppendLine();
            sb.AppendLine("## User");
            sb.AppendLine();
            if (!string.IsNullOrEmpty(evt.User.Identifier)) sb.AppendLine($"- **ID:** {evt.User.Identifier}");
            if (!string.IsNullOrEmpty(evt.User.Username))   sb.AppendLine($"- **Username:** {evt.User.Username}");
            if (!string.IsNullOrEmpty(evt.User.Email))      sb.AppendLine($"- **Email:** {evt.User.Email}");
            if (!string.IsNullOrEmpty(evt.User.IpAddress))  sb.AppendLine($"- **IP:** {evt.User.IpAddress}");
        }

        var displayTags = evt.Tags.Where(t => t.Key != "environment").ToList();
        if (displayTags.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Tags");
            sb.AppendLine();
            sb.AppendLine("| Key | Value |");
            sb.AppendLine("|-----|-------|");
            foreach (var tag in displayTags)
                sb.AppendLine($"| {tag.Key} | {tag.Value} |");
        }

        if (evt.Extra is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("## Extra Data");
            sb.AppendLine();
            sb.AppendLine("| Key | Value |");
            sb.AppendLine("|-----|-------|");
            foreach (var (key, value) in evt.Extra)
                sb.AppendLine($"| {key} | {value} |");
        }

        if (breadcrumbs.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Breadcrumbs");
            sb.AppendLine();
            sb.AppendLine("| Timestamp | Category | Message | Level |");
            sb.AppendLine("|-----------|----------|---------|-------|");
            foreach (var crumb in breadcrumbs)
            {
                var ts = crumb.Timestamp.HasValue ? crumb.Timestamp.Value.ToString("HH:mm:ss") : "";
                var cat = crumb.Category ?? "";
                var msg = crumb.Message?.Replace("|", "\\|") ?? "";
                var lvl = crumb.Level ?? "";
                sb.AppendLine($"| {ts} | {cat} | {msg} | {lvl} |");
            }
        }

        return sb.ToString();
    }

    private static ICollection<StackFrame> MakeStackFrames(ParsedEvent parsedEvent)
    {
        return parsedEvent.Stacktrace.Select(frame => new StackFrame
        {
            Filename = frame.Filename?.Truncate(500),
            Function = frame.Function?.Truncate(500),
            Module = frame.Module?.Truncate(500),
            LineNumber = frame.LineNumber,
            ColumnNumber = frame.ColumnNumber,
            InApp = frame.InApp,
            ContextLine = frame.ContextLine?.Truncate(2000),
            PreContext = frame.PreContext,
            PostContext = frame.PostContext,
        }).ToList();
    }

    private static IEnumerable<EventTag> MakeTags(CapturedEvent capturedEvent, Dictionary<string, string>? eventTags, Dictionary<string, Dictionary<string, int>> tagValues)
    {
        if (eventTags.IsNullOrEmpty())
            return [];

        return eventTags.Select(tag => new EventTag
        {
            Event = capturedEvent,
            TagValueId = tagValues[tag.Key][tag.Value]
        });
    }

    public async Task<PagedResponse<EventSummary>> GetEventSummariesAsync(int issueId, EventQueryParams query)
    {
        return await QueryEventSummariesAsync(dbContext.Events.Where(e => e.IssueId == issueId), query, withTraits: true);
    }

    public async Task<EventDetailResponse?> GetEventDetailAsync(long eventId)
    {
        var e = await GetEventByIdAsync(eventId, includeStackFrames: true, includeTags: true);
        if (e is null) return null;

        var tags = e.Tags
            .Where(tv => tv.TagKey != null)
            .Select(tv => new TagSummary(tv.TagKey!.Key, tv.Value))
            .ToList();

        var stackFrames = e.StackFrames
            .Select(f => new StackFrameResponse(f.Function, f.Filename, f.LineNumber, f.ColumnNumber, f.Module, f.InApp,
                f.ContextLine, f.PreContext, f.PostContext))
            .ToList();

        EventUserResponse? user = e.User is not null
            ? new EventUserResponse(e.User.Username, e.User.Email, e.User.IpAddress, e.User.Identifier, e.User.Data)
            : null;

        var environment = tags.FirstOrDefault(t => t.Key == "environment")?.Value;

        var (exceptions, request, contexts) = ReadPayload(await GetRawEventJsonAsync(eventId));
        var hasSourceMaps = e.ReleaseId.HasValue && await sourceMapService.HasSourceMapsAsync(e.ReleaseId.Value);

        return new EventDetailResponse(
            e.Id, e.EventId, e.IssueId, e.Message, e.ExceptionType, e.Culprit, e.Level,
            e.Timestamp, e.Platform, e.Release?.RawName,
            environment, user, stackFrames, tags, e.Extra,
            exceptions is { Count: > 1 } ? exceptions : null,
            hasSourceMaps, request, contexts);
    }

    public async Task<IssueEventDetailResponse?> GetIssueEventDetailAsync(int issueId, long eventId)
    {
        var detail = await GetEventDetailAsync(eventId);
        if (detail is null) return null;

        var breadcrumbs = await GetBreadcrumbsAsync(eventId);
        var navigation = await GetAdjacentEventIdsAsync(issueId, eventId);

        return new IssueEventDetailResponse(detail, breadcrumbs, navigation);
    }

    public async Task<EventNavigationResponse> GetAdjacentEventIdsAsync(int issueId, long currentEventId)
    {
        var currentTimestamp = await dbContext.Events
            .Where(e => e.Id == currentEventId)
            .Select(e => e.Timestamp)
            .FirstOrDefaultAsync();

        // Previous = newer event (ordered by timestamp desc, the one before current)
        var nextId = await dbContext.Events
            .Where(e => e.IssueId == issueId && (e.Timestamp > currentTimestamp || (e.Timestamp == currentTimestamp && e.Id > currentEventId)))
            .OrderBy(e => e.Timestamp).ThenBy(e => e.Id)
            .Select(e => (long?)e.Id)
            .FirstOrDefaultAsync();

        // Next = older event (ordered by timestamp desc, the one after current)
        var previousId = await dbContext.Events
            .Where(e => e.IssueId == issueId && (e.Timestamp < currentTimestamp || (e.Timestamp == currentTimestamp && e.Id < currentEventId)))
            .OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id)
            .Select(e => (long?)e.Id)
            .FirstOrDefaultAsync();

        return new EventNavigationResponse(previousId, nextId);
    }

    public async Task<EventNavigationResponse> GetMergeGroupEventNavigationAsync(int mergeSetId, long currentEventId)
    {
        var currentTimestamp = await dbContext.Events
            .Where(e => e.Id == currentEventId)
            .Select(e => e.Timestamp)
            .FirstOrDefaultAsync();

        var nextId = await dbContext.Events
            .Where(e => e.Issue!.MergeSetId == mergeSetId && (e.Timestamp > currentTimestamp || (e.Timestamp == currentTimestamp && e.Id > currentEventId)))
            .OrderBy(e => e.Timestamp).ThenBy(e => e.Id)
            .Select(e => (long?)e.Id)
            .FirstOrDefaultAsync();

        var previousId = await dbContext.Events
            .Where(e => e.Issue!.MergeSetId == mergeSetId && (e.Timestamp < currentTimestamp || (e.Timestamp == currentTimestamp && e.Id < currentEventId)))
            .OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id)
            .Select(e => (long?)e.Id)
            .FirstOrDefaultAsync();

        return new EventNavigationResponse(previousId, nextId);
    }

    private static (List<ExceptionResponse>? Exceptions, EventRequestResponse? Request, List<EventContextResponse> Contexts) ReadPayload(byte[]? rawJson)
    {
        if (rawJson is null) return (null, null, []);

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            return (ExtractExceptions(root), EventPayloadReader.ReadRequest(root), EventPayloadReader.ReadContexts(root));
        }
        catch (JsonException)
        {
            return (null, null, []);
        }
    }

    private static List<ExceptionResponse>? ExtractExceptions(JsonElement root)
    {
        try
        {
            if (!root.TryGetProperty("exception", out var exceptionEl))
                return null;

            JsonElement valuesArray;
            if (exceptionEl.ValueKind == JsonValueKind.Object &&
                exceptionEl.TryGetProperty("values", out var vals))
                valuesArray = vals;
            else if (exceptionEl.ValueKind == JsonValueKind.Array)
                valuesArray = exceptionEl;
            else
                return null;

            // Deserialize into our models to reuse SelectPrimaryException
            var sentryExceptions = JsonSerializer.Deserialize<List<SentryException>>(valuesArray.GetRawText(), SnakeCaseOptions);
            if (sentryExceptions is null or { Count: 0 })
                return null;

            var primary = SentryEventParser.SelectPrimaryException(sentryExceptions);

            return sentryExceptions.Select(ex => new ExceptionResponse(
                ex.Type,
                ex.Value,
                ex.Module,
                IsPrimary: ReferenceEquals(ex, primary),
                IsSynthetic: ex.Mechanism?.Synthetic == true,
                StackFrames: ex.Stacktrace?.Frames?
                    .Select(f => new StackFrameResponse(f.Function, f.Filename, f.LineNumber, f.ColumnNumber, f.Module, f.InApp == true))
                    .Reverse()
                    .ToList() ?? []
            )).ToList();
        }
        catch
        {
            return null;
        }
    }

    public async Task<List<BreadcrumbResponse>> GetBreadcrumbsAsync(long eventId)
    {
        var rawBytes = await GetRawEventJsonAsync(eventId);
        if (rawBytes is null) return [];

        try
        {
            using var doc = JsonDocument.Parse(rawBytes);
            var root = doc.RootElement;

            if (!root.TryGetProperty("breadcrumbs", out var breadcrumbsEl))
                return [];

            JsonElement valuesArray;
            if (breadcrumbsEl.ValueKind == JsonValueKind.Object &&
                breadcrumbsEl.TryGetProperty("values", out var vals))
                valuesArray = vals;
            else if (breadcrumbsEl.ValueKind == JsonValueKind.Array)
                valuesArray = breadcrumbsEl;
            else
                return [];

            var breadcrumbs = new List<BreadcrumbResponse>();
            foreach (var item in valuesArray.EnumerateArray())
            {
                DateTime? timestamp = null;
                if (item.TryGetProperty("timestamp", out var ts))
                {
                    if (ts.ValueKind == JsonValueKind.Number)
                        timestamp = DateTimeOffset.FromUnixTimeSeconds((long)ts.GetDouble()).UtcDateTime;
                    else if (ts.ValueKind == JsonValueKind.String && DateTime.TryParse(ts.GetString(), out var parsed))
                        timestamp = parsed.ToUniversalTime();
                }

                Dictionary<string, object>? data = null;
                if (item.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
                {
                    data = new Dictionary<string, object>();
                    foreach (var prop in dataEl.EnumerateObject())
                    {
                        data[prop.Name] = prop.Value.ValueKind switch
                        {
                            JsonValueKind.String => prop.Value.GetString()!,
                            JsonValueKind.Number => prop.Value.GetDouble(),
                            JsonValueKind.True => true,
                            JsonValueKind.False => false,
                            _ => prop.Value.GetRawText()
                        };
                    }
                }

                breadcrumbs.Add(new BreadcrumbResponse(
                    timestamp,
                    item.TryGetProperty("category", out var cat) ? cat.GetString() : null,
                    item.TryGetProperty("message", out var msg) ? msg.GetString() : null,
                    item.TryGetProperty("level", out var lvl) ? lvl.GetString() : null,
                    item.TryGetProperty("type", out var typ) ? typ.GetString() : null,
                    data));
            }

            breadcrumbs.Reverse();
            return breadcrumbs;
        }
        catch
        {
            return [];
        }
    }
}
