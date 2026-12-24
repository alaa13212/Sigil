using Sigil.Application.Models.Events;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Models.MergeSets;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Issues;

/// <param name="Context">Circumstances of a representative event, for an issue without a culprit.</param>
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
    bool IsUnviewed = false,
    IssueContext? Context = null);

/// <summary>What is known about an issue whose events name no place in the code, as those of a plain message.</summary>
/// <param name="Transaction">What the application was doing: a screen of a mobile app, a job, or a route.</param>
/// <param name="Logger">Name of the logger that reported the event.</param>
public record IssueContext(string? Transaction, string? Logger, string? Release, string? Environment);

/// <param name="TitlePattern">What the messages of the group have in common, when they differ in some values.</param>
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
    List<ExternalIssueLinkResponse>? ExternalLinks = null,
    string? TitlePattern = null);

/// <summary>How many issues match a listing in each status, ignoring the status the listing is filtered by.</summary>
public record IssueStatusCounts(Dictionary<IssueStatus, int> ByStatus)
{
    public int Total => ByStatus.Values.Sum();

    /// <summary>Issues in <paramref name="status"/>, or in any status when it is <c>null</c>.</summary>
    public int For(IssueStatus? status) => status is { } value ? ByStatus.GetValueOrDefault(value) : Total;
}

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
