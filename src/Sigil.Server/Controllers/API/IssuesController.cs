using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Enums;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;
using PageType = Sigil.Domain.Enums.PageType;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class IssuesController(
    IIssueService issueService,
    IIssueInboxService inboxService,
    IIssueActivityService activityService,
    IIssueActivityLogger activityLogger,
    IProjectEntityAccess projectEntityAccess,
    IBookmarkService bookmarkService,
    IProjectAccessService projectAccess) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/issues")]
    public async Task<IActionResult> List(
        int projectId,
        [FromQuery] IssueStatus? status,
        [FromQuery] Severity? level,
        [FromQuery] Priority? priority,
        [FromQuery] string? search,
        [FromQuery] Guid? assignedToId,
        [FromQuery] DateTimeOffset? since,
        [FromQuery] DateTimeOffset? until,
        [FromQuery] IssueSortBy sortBy = IssueSortBy.LastSeen,
        [FromQuery] bool sortDesc = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] bool bookmarked = false,
        [FromQuery] bool includeViewedInfo = false)
    {
        if (await projectEntityAccess.GetProjectByIdAsync(projectId) is null)
            return NotFound();

        var userId = GetUserId();
        var criteria = IssueSearchParser.ParseCriteria(search);
        var query = new IssueQueryParams
        {
            Status = status,
            Priority = priority,
            Level = level,
            Search = search,
            AssignedToId = assignedToId,
            SortBy = sortBy,
            SortDescending = sortDesc,
            Since = since,
            Until = until,
            Page = page,
            PageSize = Math.Clamp(pageSize, 1, 100),
            BookmarkedByUserId = bookmarked || criteria.Bookmarked ? userId : null,
            ViewerUserId = includeViewedInfo || NeedsViewer(criteria) ? userId : null
        };

        PagedResponse<IssueSummary> summaries;
        try
        {
            summaries = await issueService.GetIssueSummariesAsync(projectId, query);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (userId.HasValue)
            await issueService.RecordPageViewAsync(userId.Value, projectId, PageType.Issues);

        return Ok(summaries);
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/issues/status-counts")]
    public async Task<IActionResult> StatusCounts(
        int projectId,
        [FromQuery] Severity? level,
        [FromQuery] string? search,
        [FromQuery] DateTimeOffset? since,
        [FromQuery] DateTimeOffset? until,
        [FromQuery] bool bookmarked = false)
    {
        var userId = GetUserId();
        var criteria = IssueSearchParser.ParseCriteria(search);
        var query = new IssueQueryParams
        {
            Level = level,
            Search = search,
            Since = since,
            Until = until,
            BookmarkedByUserId = bookmarked || criteria.Bookmarked ? userId : null,
            ViewerUserId = NeedsViewer(criteria) ? userId : null
        };

        try
        {
            return Ok(await issueService.GetStatusCountsAsync(projectId, query));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/issues/changes")]
    public async Task<IActionResult> Changes(
        int projectId,
        [FromQuery] DateTimeOffset? after,
        [FromQuery] IssueStatus? status,
        [FromQuery] Severity? level,
        [FromQuery] string? search,
        [FromQuery] DateTimeOffset? since,
        [FromQuery] DateTimeOffset? until,
        [FromQuery] bool bookmarked = false)
    {
        var userId = GetUserId();
        var criteria = IssueSearchParser.ParseCriteria(search);
        var query = new IssueQueryParams
        {
            Status = status,
            Level = level,
            Search = search,
            Since = since,
            Until = until,
            BookmarkedByUserId = bookmarked || criteria.Bookmarked ? userId : null,
            ViewerUserId = NeedsViewer(criteria) ? userId : null
        };

        try
        {
            return Ok(await issueService.GetChangesAsync(projectId, query, after?.UtcDateTime));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [AnySignedInUser("Lists issues of the projects the caller can see.")]
    [HttpGet("api/inbox")]
    public async Task<IActionResult> Inbox([FromQuery] IssueInboxView view = IssueInboxView.Active, [FromQuery] int limit = 8)
    {
        if (GetUserId() is not { } userId) return Unauthorized();

        return Ok(await inboxService.GetInboxAsync(view, userId, Math.Clamp(limit, 1, 50)));
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpPost("api/projects/{projectId:int}/issues/affected-users")]
    public async Task<IActionResult> AffectedUsers(int projectId, [FromBody] List<int> issueIds)
    {
        if (issueIds.Count > MaxAffectedUserIssues)
            return BadRequest(new { error = $"At most {MaxAffectedUserIssues} issues can be counted at once." });

        return Ok(await issueService.GetAffectedUserCountsAsync(projectId, issueIds));
    }

    private const int MaxAffectedUserIssues = 100;

    /// <summary>Whether the search depends on who runs it.</summary>
    private static bool NeedsViewer(IssueSearchCriteria criteria) =>
        criteria.Unviewed || criteria.Assignment == IssueAssignmentFilter.Mine;

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpGet("api/issues/{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var detail = await issueService.GetIssueDetailAsync(id);
        if (detail is null) return NotFound();

        var userId = GetUserId();
        if (userId.HasValue)
            await bookmarkService.RecordIssueViewAsync(id, userId.Value);

        return Ok(detail);
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpPut("api/issues/{id:int}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] UpdateStatusRequest request)
    {
        var userId = GetUserId();
        var issue = await issueService.UpdateIssueStatusAsync(id, request.Status, userId, request.IgnoreFutureEvents);
        return Ok(new { issue.Id, issue.Status });
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpPut("api/issues/{id:int}/assign")]
    public async Task<IActionResult> Assign(int id, [FromBody] AssignRequest request)
    {
        var userId = GetUserId();
        try
        {
            var issue = await issueService.AssignIssueAsync(id, request.UserId, userId);
            return Ok(new { issue.Id, issue.AssignedToId });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpPut("api/issues/{id:int}/priority")]
    public async Task<IActionResult> UpdatePriority(int id, [FromBody] UpdatePriorityRequest request)
    {
        Guid? userId = GetUserId();
        var issue = await issueService.UpdateIssuePriorityAsync(id, request.Priority, userId);
        return Ok(new { issue.Id, issue.Priority });
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [HttpPost("api/projects/{projectId:int}/issues/bulk")]
    public async Task<IActionResult> BulkUpdate(int projectId, [FromBody] BulkIssueActionRequest request)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        try
        {
            var updated = await issueService.BulkUpdateIssuesAsync(projectId, request, userId.Value);
            return Ok(new { updated });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanDeleteIssue)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpDelete("api/issues/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await issueService.DeleteIssueAsync(id);
        return deleted ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpGet("api/issues/{id:int}/activity")]
    public async Task<IActionResult> Activity(int id, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        return Ok(await activityService.GetActivitySummariesAsync(id, page, Math.Clamp(pageSize, 1, 100)));
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpGet("api/issues/{id:int}/similar")]
    public async Task<IActionResult> Similar(int id)
    {
        return Ok(await issueService.GetSimilarIssuesAsync(id));
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpPost("api/issues/{id:int}/comments")]
    public async Task<IActionResult> AddComment(int id, [FromBody] AddCommentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest("Comment cannot be empty.");

        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var activity = await activityLogger.LogActivityAsync(id, IssueActivityAction.Commented, userId.Value, request.Message.Trim());
        return Ok(new ActivityResponse(activity.Id, activity.Action, activity.Message, activity.Timestamp, null, userId.Value));
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpGet("api/issues/{id:int}/histogram")]
    public async Task<IActionResult> GetHistogram(int id, [FromQuery] int days = 14, [FromQuery] TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        return Ok(await issueService.GetHistogramAsync(id, Math.Clamp(days, 1, 90), granularity));
    }

    [AnySignedInUser("Leaves out issues of projects the caller cannot see.")]
    [HttpPost("api/issues/histogram/bulk")]
    public async Task<IActionResult> GetBulkHistograms([FromBody] List<int> issueIds, [FromQuery] int days = 14, [FromQuery] TimeSeriesGranularity granularity = TimeSeriesGranularity.Auto)
    {
        var visible = await projectAccess.FilterVisibleIssuesAsync(issueIds);
        if (visible.Count == 0) return Ok(new Dictionary<int, TimeSeries>());
        return Ok(await issueService.GetBulkHistogramsAsync(visible, Math.Clamp(days, 1, 90), granularity));
    }

}
