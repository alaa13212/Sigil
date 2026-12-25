using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Releases;

/// <param name="Health">Not set when the release reported no sessions.</param>
public record ReleaseHealthSummary(
    int Id,
    string RawName,
    string? SemanticVersion,
    DateTime FirstSeenAt,
    int TotalEvents,
    int NewIssues,
    int RegressionCount,
    int AffectedIssues,
    DateTime? LastEventAt,
    SessionHealth? Health = null);

/// <param name="Health">Not set when the release reported no sessions.</param>
/// <param name="Environments">Health in each environment, the most used first.</param>
public record ReleaseDetailResponse(
    int Id,
    string RawName,
    string? SemanticVersion,
    string? Package,
    string? Build,
    string? CommitSha,
    DateTime FirstSeenAt,
    int TotalEvents,
    int NewIssues,
    int RegressionCount,
    int AffectedIssues,
    List<ReleaseIssueSummary> TopIssues,
    SessionHealth? Health = null,
    List<EnvironmentHealth>? Environments = null);

public record ReleaseIssueSummary(
    int IssueId,
    string? Title,
    string? ExceptionType,
    int EventCount,
    bool IsNew,
    Severity Level);
