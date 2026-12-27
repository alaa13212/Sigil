using Sigil.Application.Models.Monitors;
using Sigil.Domain.Enums;

namespace Sigil.Server.Client.Services;

/// <summary>Puts scheduled jobs and their runs into words.</summary>
public static class CronMonitorText
{
    /// <summary>When the job runs, such as <c>0 3 * * * (Europe/Berlin)</c> or <c>every 2 hours</c>.</summary>
    public static string Schedule(CronMonitorResponse monitor)
    {
        if (monitor.Schedule is not { } schedule) return "No schedule";
        if (monitor.ScheduleType == CronScheduleType.Crontab)
            return monitor.TimeZone is null or "UTC" ? schedule : $"{schedule} ({monitor.TimeZone})";

        return schedule.StartsWith("1 ", StringComparison.Ordinal) ? $"every {schedule[2..]}" : $"every {schedule}s";
    }

    public static string Run(CheckInStatus status) => status switch
    {
        CheckInStatus.InProgress => "Running",
        CheckInStatus.Ok => "Successful",
        CheckInStatus.Error => "Failed",
        CheckInStatus.Missed => "Missed",
        CheckInStatus.TimedOut => "Timed out",
        _ => status.ToString(),
    };

    /// <summary>What happened to a job, to follow its name.</summary>
    public static string Problem(CheckInStatus status) => status switch
    {
        CheckInStatus.Missed => "did not start in time",
        CheckInStatus.TimedOut => "did not finish in time",
        _ => "failed",
    };

    public static string RunColor(CheckInStatus status) => status switch
    {
        CheckInStatus.Ok => "var(--color-success)",
        CheckInStatus.InProgress => "var(--color-info)",
        CheckInStatus.Error => "var(--color-error)",
        _ => "var(--color-warning)",
    };

    public static string Status(CronMonitorStatus status) => status switch
    {
        CronMonitorStatus.Waiting => "Waiting",
        CronMonitorStatus.Ok => "OK",
        _ => "Failing",
    };

    public static string StatusColor(CronMonitorStatus status) => status switch
    {
        CronMonitorStatus.Ok => "var(--color-success)",
        CronMonitorStatus.Failing => "var(--color-error)",
        _ => "var(--muted)",
    };

    public static string Duration(double seconds) => seconds switch
    {
        < 1 => $"{seconds * 1000:F0} ms",
        < 60 => $"{seconds:0.#} s",
        < 3600 => $"{(int)seconds / 60}m {(int)seconds % 60}s",
        _ => $"{(int)seconds / 3600}h {(int)seconds % 3600 / 60}m",
    };

    /// <summary>How long until a time to come, or that it is due.</summary>
    public static string Until(DateTime utcTime)
    {
        var span = utcTime - DateTime.UtcNow;
        return span.TotalMinutes < 1 ? "due now"
            : span.TotalHours < 1 ? $"in {(int)span.TotalMinutes}m"
            : span.TotalDays < 1 ? $"in {(int)span.TotalHours}h"
            : $"in {(int)span.TotalDays}d";
    }
}
