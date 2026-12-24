using Sigil.Application.Models;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Interfaces;

public interface IIssueService
{
    // Entity access (internal use)
    Task<Issue?> GetIssueByIdAsync(int issueId, bool includeTags = false, bool includeEvents = false);
    Task<(List<Issue> Items, int TotalCount)> GetIssuesAsync(int projectId, IssueQueryParams query);

    // DTO access (UI/API)
    Task<PagedResponse<IssueSummary>> GetIssueSummariesAsync(int projectId, IssueQueryParams query);
    Task<IssueDetailResponse?> GetIssueDetailAsync(int issueId);

    // Mutations
    Task<Issue> UpdateIssueStatusAsync(int issueId, IssueStatus status, Guid? userId = null, bool ignoreFutureEvents = false);
    Task<Issue> AssignIssueAsync(int issueId, Guid? assignToUserId, Guid? actionByUserId = null);
    Task<Issue> UpdateIssuePriorityAsync(int issueId, Priority priority, Guid? userId = null);
    Task<bool> DeleteIssueAsync(int issueId);

    /// <summary>
    /// Applies one action to a batch of issues of <paramref name="projectId"/> and returns how many it covered.
    /// The batch is rejected as a whole when any issue is not in the project.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The batch is empty or too large, names no action or several, or names an assignee who cannot see the project.
    /// </exception>
    Task<int> BulkUpdateIssuesAsync(int projectId, BulkIssueActionRequest request, Guid userId);

    // Discovery
    Task<List<IssueSummary>> GetSimilarIssuesAsync(int issueId);

    // View tracking
    Task RecordPageViewAsync(Guid userId, int projectId, PageType pageType);

    // Histogram
    Task<TimeSeries> GetHistogramAsync(int issueId, int days = 14, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);
    Task<Dictionary<int, TimeSeries>> GetBulkHistogramsAsync(List<int> issueIds, int days = 14, TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto);
}
