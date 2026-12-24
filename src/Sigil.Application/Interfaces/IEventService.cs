using Sigil.Application.Models;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Shared;
using Sigil.Domain.Entities;

namespace Sigil.Application.Interfaces;

public interface IEventService
{
    // Entity access (internal use)
    Task<CapturedEvent?> GetEventByIdAsync(long eventId, bool includeStackFrames = false, bool includeTags = false);
    Task<(List<CapturedEvent> Items, int TotalCount)> GetEventsForIssueAsync(int issueId, EventQueryParams query);
    Task<byte[]?> GetRawEventJsonAsync(long eventId);
    Task<string?> GetEventMarkdownAsync(long eventId);

    // DTO access (UI/API)
    Task<PagedResponse<EventSummary>> GetEventSummariesAsync(int issueId, EventQueryParams query);
    Task<PagedResponse<EventSummary>> SearchEventsAsync(int projectId, EventQueryParams query);
    Task<TimeSeries> GetProjectEventSeriesAsync(int projectId, int days = 7, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);

    /// <summary>
    /// Events of a project between two instants, for a chart above a listing of the same range. An open start
    /// reaches back to the first event, at most a year; an open end is now.
    /// </summary>
    /// <exception cref="ArgumentException">The range is reversed or longer than a year.</exception>
    Task<TimeSeries> GetProjectEventSeriesAsync(int projectId, DateRange range, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);

    /// <summary>
    /// The same for one issue. The series is empty when the caller may not see the project of the issue.
    /// </summary>
    /// <inheritdoc cref="GetProjectEventSeriesAsync(int, DateRange, TimeSeriesGranularity)" path="/exception"/>
    Task<TimeSeries> GetIssueEventSeriesAsync(int issueId, DateRange range, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);

    Task<TimeSeries> GetDashboardEventSeriesAsync(int days = 7, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);
    Task<Dictionary<int, TimeSeries>> GetBulkProjectEventSeriesAsync(int days = 7, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);
    Task<EventDetailResponse?> GetEventDetailAsync(long eventId);
    Task<IssueEventDetailResponse?> GetIssueEventDetailAsync(int issueId, long eventId);
    Task<List<BreadcrumbResponse>> GetBreadcrumbsAsync(long eventId);
    Task<EventNavigationResponse> GetAdjacentEventIdsAsync(int issueId, long currentEventId);
    Task<EventNavigationResponse> GetMergeGroupEventNavigationAsync(int mergeSetId, long currentEventId);
}
