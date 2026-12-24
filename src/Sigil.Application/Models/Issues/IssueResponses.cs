using Sigil.Application.Models.Events;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Models.MergeSets;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Issues;

public record IssueSummary(
    int Id,
    string? Title,
    string? ExceptionType,
    string? Culprit,
    IssueStatus Status,
    Priority Priority,
    Severity Level,
    DateTime FirstSeen,
    DateTime LastSeen,
    int OccurrenceCount,
    string? AssignedToName,
    int? MergeSetId = null,
    int MergeSetSize = 0,
    ISet<string>? SystemTagKeys = null,
    bool IsUnviewed = false);

public record IssueDetailResponse(
    int Id,
    int ProjectId,
    string? Title,
    string? ExceptionType,
    string? Culprit,
    string Fingerprint,
    IssueStatus Status,
    Priority Priority,
    Severity Level,
    DateTime FirstSeen,
    DateTime LastSeen,
    int OccurrenceCount,
    string? AssignedToName,
    Guid? AssignedToId,
    string? ResolvedByName,
    DateTime? ResolvedAt,
    List<IssueTagGroup> Tags,
    EventSummary? SuggestedEvent,
    string? FirstRelease,
    string? LastRelease,
    MergeSetResponse? MergeSet = null,
    List<ExternalIssueLinkResponse>? ExternalLinks = null);

public record IssueTagGroup(string Key, List<IssueTagValue> Values, int TotalCount);

public record IssueTagValue(string Value, int Count);

public record UpdateStatusRequest(IssueStatus Status, bool IgnoreFutureEvents = false);

public record AssignRequest(Guid? UserId);

public record UpdatePriorityRequest(Priority Priority);

/// <summary>One action applied to a batch of issues of a project.</summary>
/// <param name="IssueIds">Issues to act on, at most <see cref="MaxIssues"/>.</param>
/// <param name="Status">Status to set on every issue.</param>
/// <param name="IgnoreFutureEvents">Creates a fingerprint filter per issue when the status is <c>Ignored</c>.</param>
/// <param name="AssignToUserId">User to assign every issue to.</param>
/// <param name="Unassign">Clears the assignee of every issue.</param>
/// <param name="Bookmarked">Bookmark state to set on every issue.</param>
/// <param name="Priority">Priority to set on every issue.</param>
public record BulkIssueActionRequest(
    List<int> IssueIds,
    IssueStatus? Status = null,
    bool IgnoreFutureEvents = false,
    Guid? AssignToUserId = null,
    bool Unassign = false,
    bool? Bookmarked = null,
    Priority? Priority = null)
{
    public const int MaxIssues = 100;
}

public record AddCommentRequest(string Message);
