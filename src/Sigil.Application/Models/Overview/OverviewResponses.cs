using Sigil.Application.Models.Releases;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Overview;

/// <summary>What kept the events of a project from arriving.</summary>
/// <param name="Failed">Requests that were stored but could not be processed, and still can be tried again.</param>
/// <param name="RateLimited">Requests refused in the last 24 hours because of a rate limit.</param>
/// <param name="Dropped">Requests lost in the last 24 hours because they could not be stored.</param>
public record IngestionProblems(int Failed, int RateLimited, int Dropped)
{
    public bool Any => Failed > 0 || RateLimited > 0 || Dropped > 0;
}

/// <summary>One project on the overview of its team.</summary>
/// <param name="Events">Events inside the window.</param>
/// <param name="OpenIssues">Open issues, with a merge set counted once.</param>
/// <param name="NewIssues">Open issues first seen inside the window.</param>
/// <param name="RegressedIssues">Open issues that came back after they were resolved.</param>
/// <param name="Quiet">Set when a project that used to report every day stopped.</param>
public record TeamProjectOverview(
    int Id,
    string Name,
    Platform Platform,
    int Events,
    int OpenIssues,
    int NewIssues,
    int RegressedIssues,
    DateTime? LastEventAt,
    LatestRelease? LatestRelease,
    QuietProject? Quiet);

/// <param name="NewIssues">Issues first seen since the release came out and that occurred in it.</param>
/// <param name="AffectedIssues">Issues that occurred in the release.</param>
/// <param name="Health">Not set when the release reported no sessions.</param>
public record LatestRelease(int Id, string Name, DateTime FirstSeenAt, int NewIssues, int AffectedIssues, SessionHealth? Health = null);

/// <summary>A project whose events stopped.</summary>
/// <param name="EventsBefore">Events in the week before they stopped.</param>
public record QuietProject(int EventsBefore)
{
    /// <summary>How long a project has to be silent.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromHours(24);

    /// <summary>The time before the silence that shows what is usual for the project.</summary>
    public static readonly TimeSpan Before = TimeSpan.FromDays(7);

    /// <summary>Days with events before the silence from which on it is unusual.</summary>
    private const int UsualDays = 5;

    /// <summary>Tells whether the silence of a project is worth a look, or <c>null</c> when it is not silent or often is.</summary>
    /// <param name="daysBefore">Days of the week before the silence that had events.</param>
    public static QuietProject? Detect(int recentEvents, int eventsBefore, int daysBefore) =>
        recentEvents == 0 && daysBefore >= UsualDays ? new QuietProject(eventsBefore) : null;
}
