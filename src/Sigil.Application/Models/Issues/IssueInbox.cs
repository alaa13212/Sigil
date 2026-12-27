using Sigil.Application.Models.Monitors;
using Sigil.Application.Models.Releases;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Issues;

/// <summary>Reason an open issue is worth looking at first.</summary>
public enum IssueInboxView
{
    /// <summary>Matters the most by severity, recent events, affected users and whether it came back.</summary>
    Important,

    /// <summary>First seen in the last seven days.</summary>
    New,

    /// <summary>Received events again after it was resolved.</summary>
    Regressed,

    /// <summary>Received the most events in the last 24 hours.</summary>
    Active,
}

/// <param name="View">Which issues to return.</param>
/// <param name="Limit">Most issues to return.</param>
/// <param name="ProjectId">Only issues of this project.</param>
/// <param name="TeamId">Only issues of the projects of this team.</param>
public record IssueInboxQuery(IssueInboxView View, int Limit, int? ProjectId = null, int? TeamId = null);

/// <param name="Items">The first issues of the requested view, most urgent first.</param>
/// <param name="Counts">Issues in every view, including the ones not requested.</param>
/// <param name="Drops">Releases that crash clearly more often than the one before, the worst first.</param>
/// <param name="Monitors">Scheduled jobs that are failing, the latest first.</param>
public record IssueInboxResponse(List<IssueInboxItem> Items, Dictionary<IssueInboxView, int> Counts, List<CrashFreeDrop> Drops, List<FailingCronMonitor> Monitors);

/// <param name="RecentEvents">Events received in the last 24 hours.</param>
/// <param name="IsRegressed">Whether the issue came back after it was resolved.</param>
/// <param name="AffectedUsers">Distinct users in the events of the last seven days. Only known in <see cref="IssueInboxView.Important"/>.</param>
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
    int RecentEvents,
    bool IsRegressed = false,
    int? AffectedUsers = null);

/// <summary>What happened to the issues of a listing since it was loaded.</summary>
/// <param name="Latest">Instant of the newest change among the matching issues, to pass to the next check.</param>
/// <param name="Updated">Matching issues that changed or received events after the given instant.</param>
public record IssueListChanges(DateTime? Latest, int Updated);
