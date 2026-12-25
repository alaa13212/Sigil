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

    /// <summary>Counts the issues that match <paramref name="query"/> per status, whatever status it asks for.</summary>
    Task<IssueStatusCounts> GetStatusCountsAsync(int projectId, IssueQueryParams query);

    /// <summary>
    /// Distinct users in the stored events of each issue. The primary issue of a merge set counts the users of the
    /// whole set. Issues without any identified user are left out.
    /// </summary>
    Task<Dictionary<int, int>> GetAffectedUserCountsAsync(int projectId, List<int> issueIds);

    /// <summary>
    /// Tells how many issues that match <paramref name="query"/> changed or received events after
    /// <paramref name="since"/>, or none when it is <c>null</c>.
    /// </summary>
    Task<IssueListChanges> GetChangesAsync(int projectId, IssueQueryParams query, DateTime? since);

    // Mutations
    /// <param name="ignoreUntil">Opens an ignored issue again when it is reached.</param>
    /// <exception cref="InvalidOperationException"><paramref name="ignoreUntil"/> cannot be applied.</exception>
    Task<Issue> UpdateIssueStatusAsync(int issueId, IssueStatus status, Guid? userId = null, bool ignoreFutureEvents = false, IgnoreUntil? ignoreUntil = null);
    Task<Issue> UpdateIssuePriorityAsync(int issueId, Priority priority, Guid? userId = null);
    Task<bool> DeleteIssueAsync(int issueId);

    /// <summary>
    /// Applies one action to a batch of issues of <paramref name="projectId"/> and returns how many it covered.
    /// The batch is rejected as a whole when any issue is not in the project.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The batch is empty or too large, names no action or several, or its limit for ignoring cannot be applied.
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
