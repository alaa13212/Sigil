using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Projects;

public record ProjectResponse(int Id, string Name, Platform Platform, string ApiKey);

public record ProjectDetailResponse(int Id, string Name, Platform Platform, string ApiKey, string Dsn, int? TeamId);

/// <summary>Headline numbers of one project, as shown on the dashboard.</summary>
/// <param name="IssueCount">Issues in any status, lifetime, with a merge set counted once.</param>
/// <param name="EventCount">Stored events, lifetime.</param>
/// <param name="WindowDays">Length of the trailing window the in-window counts cover.</param>
/// <param name="IssuesInWindow">Issues first seen inside the window.</param>
/// <param name="EventsInWindow">Events captured inside the window.</param>
/// <param name="OpenIssueCount">Open issues, with a merge set counted once.</param>
/// <param name="LastEventAt">When the newest stored event occurred, or <c>null</c> when none has arrived.</param>
public record ProjectOverviewResponse(
    int Id,
    string Name,
    Platform Platform,
    int IssueCount,
    int EventCount,
    int WindowDays,
    int IssuesInWindow,
    int EventsInWindow,
    int OpenIssueCount,
    DateTime? LastEventAt);

/// <summary>A user who can see a project, and so can be given one of its issues.</summary>
public record ProjectMemberResponse(Guid UserId, string? DisplayName, string? Email)
{
    /// <summary>Display name, or the email address for a user who has not set one.</summary>
    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? Email ?? "Unknown user" : DisplayName;
}

public record CreateProjectRequest(string Name, Platform Platform, int? TeamId = null);

public record UpdateProjectRequest(string Name);
