using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Monitors;

/// <summary>A scheduled job in one environment.</summary>
/// <param name="Schedule">A crontab expression, or an interval such as <c>2 hour</c>.</param>
/// <param name="NextExpectedAt">When the next run should start, or <c>null</c> without a schedule that can be read.</param>
/// <param name="Recent">The latest runs, oldest first.</param>
public record CronMonitorResponse(
    int Id,
    int ProjectId,
    string Slug,
    string Environment,
    CronScheduleType ScheduleType,
    string? Schedule,
    string? TimeZone,
    int MarginMinutes,
    int MaxRuntimeMinutes,
    int FailureThreshold,
    int RecoveryThreshold,
    CronMonitorStatus Status,
    DateTime? FailingSince,
    DateTime? LastCheckInAt,
    DateTime? NextExpectedAt,
    List<CronCheckInResponse> Recent);

/// <param name="StartedAt">For a missed run, when it should have started.</param>
public record CronCheckInResponse(
    long Id,
    CheckInStatus Status,
    bool IsLate,
    DateTime? ExpectedAt,
    DateTime StartedAt,
    DateTime? FinishedAt,
    double? DurationSeconds,
    string? Release);

/// <summary>A scheduled job that needs attention.</summary>
/// <param name="Problem">How its latest failed run went.</param>
public record FailingCronMonitor(int Id, int ProjectId, string ProjectName, string Slug, string Environment, CheckInStatus Problem, DateTime Since);
