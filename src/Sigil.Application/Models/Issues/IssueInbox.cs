using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Issues;

/// <summary>Reason an open issue is worth looking at first.</summary>
public enum IssueInboxView
{
    /// <summary>Received the most events in the last 24 hours.</summary>
    Active,

    /// <summary>First seen in the last seven days.</summary>
    New,

    /// <summary>Received events again after it was resolved.</summary>
    Regressed,

    /// <summary>Assigned to the user who asks.</summary>
    Mine,
}

/// <param name="Items">The first issues of the requested view, most urgent first.</param>
/// <param name="Counts">Issues in every view, including the ones not requested.</param>
public record IssueInboxResponse(List<IssueInboxItem> Items, Dictionary<IssueInboxView, int> Counts);

/// <param name="RecentEvents">Events received in the last 24 hours.</param>
public record IssueInboxItem(
    int Id,
    int ProjectId,
    string ProjectName,
    string? Title,
    string? ExceptionType,
    string? Culprit,
    Severity Level,
    DateTime FirstSeen,
    DateTime LastSeen,
    int OccurrenceCount,
    int RecentEvents);

/// <summary>What happened to the issues of a listing since it was loaded.</summary>
/// <param name="Latest">Instant of the newest change among the matching issues, to pass to the next check.</param>
/// <param name="Updated">Matching issues that changed or received events after the given instant.</param>
public record IssueListChanges(DateTime? Latest, int Updated);
