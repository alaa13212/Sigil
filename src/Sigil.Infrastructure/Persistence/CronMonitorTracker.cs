using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Keeps the monitors of scheduled jobs up to date with what the jobs report, and with what they fail to report.</summary>
internal class CronMonitorTracker(SigilDbContext dbContext, IDateTime dateTime, IAlertEvaluationService alerts, ILogger<CronMonitorTracker> logger)
{
    /// <summary>More jobs than this in one project come from names that are different every time.</summary>
    internal const int MaxMonitorsPerProject = 1000;

    /// <summary>A run that starts this little before its time is the one expected, as clocks differ.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(30);

    /// <summary>Stores what a job reported, and creates its monitor with the first report.</summary>
    public async Task RecordAsync(int projectId, CheckInUpdate update, DateTime receivedAt)
    {
        var monitor = await GetOrCreateMonitorAsync(projectId, update, receivedAt);
        if (monitor is null) return;

        var checkIn = await FindCheckInAsync(monitor.Id, update);

        // The SDK sends a report again when it got no answer
        if (checkIn is not null && checkIn.Status == update.Status) return;
        // A run that has ended cannot start again, as reports may arrive in another order
        if (checkIn is not null && update.Status == CheckInStatus.InProgress) return;

        if (checkIn is null)
        {
            var startedAt = receivedAt - TimeSpan.FromSeconds(update.Status == CheckInStatus.InProgress ? 0 : update.DurationSeconds ?? 0);
            checkIn = await StartAsync(monitor, startedAt);
            checkIn.CheckInId = update.CheckInId ?? Guid.NewGuid();
        }

        // One run fails only once, also when it ends with an error after it took too long
        var countedAsFailed = HasFailed(checkIn.Status) && HasFailed(update.Status);
        checkIn.Status = update.Status;
        checkIn.Release = update.Release ?? checkIn.Release;
        monitor.LastCheckInAt = receivedAt;
        if (update.Status != CheckInStatus.InProgress)
        {
            checkIn.FinishedAt = receivedAt;
            checkIn.DurationSeconds = update.DurationSeconds ?? Math.Max(0, (receivedAt - checkIn.StartedAt).TotalSeconds);
        }

        var failed = !countedAsFailed && ApplyResult(monitor, checkIn);
        await dbContext.SaveChangesAsync();
        if (failed) await alerts.EvaluateMonitorAsync(monitor, checkIn);
    }

    /// <summary>Notes the runs that did not start or end in time.</summary>
    /// <param name="listeningSince">When this server started. Reports before that may have been lost, so nothing is said about them.</param>
    public async Task CheckAsync(DateTime listeningSince, CancellationToken ct = default)
    {
        var now = dateTime.UtcNow;

        var overdue = await dbContext.CronMonitors.AsTracking()
            .Where(m => m.NextExpectedAt != null && m.NextExpectedAt.Value.AddMinutes(m.MarginMinutes) < now)
            .ToListAsync(ct);
        foreach (var monitor in overdue)
        {
            var expected = monitor.NextExpectedAt!.Value;
            if (expected < listeningSince)
            {
                monitor.NextExpectedAt = Next(monitor, monitor.ScheduleType == CronScheduleType.Interval ? now : listeningSince);
                await dbContext.SaveChangesAsync(ct);
                continue;
            }

            var missed = new CronCheckIn { MonitorId = monitor.Id, Status = CheckInStatus.Missed, ExpectedAt = expected, StartedAt = expected };
            dbContext.CronCheckIns.Add(missed);
            monitor.NextExpectedAt = Next(monitor, expected);
            await FailAsync(monitor, missed, ct);
        }

        var running = await dbContext.CronCheckIns.AsTracking()
            .Include(c => c.Monitor)
            .Where(c => c.Status == CheckInStatus.InProgress && c.StartedAt.AddMinutes(c.Monitor!.MaxRuntimeMinutes) < now)
            .OrderBy(c => c.StartedAt)
            .ToListAsync(ct);
        foreach (var checkIn in running)
        {
            checkIn.Status = CheckInStatus.TimedOut;
            if (checkIn.StartedAt < listeningSince)
                await dbContext.SaveChangesAsync(ct);
            else
                await FailAsync(checkIn.Monitor!, checkIn, ct);
        }
    }

    private async Task FailAsync(CronMonitor monitor, CronCheckIn checkIn, CancellationToken ct)
    {
        var failed = ApplyResult(monitor, checkIn);
        await dbContext.SaveChangesAsync(ct);
        if (failed) await alerts.EvaluateMonitorAsync(monitor, checkIn);
    }

    private async Task<CronMonitor?> GetOrCreateMonitorAsync(int projectId, CheckInUpdate update, DateTime receivedAt)
    {
        var monitor = await dbContext.CronMonitors.AsTracking()
            .FirstOrDefaultAsync(m => m.ProjectId == projectId && m.Slug == update.Slug && m.Environment == update.Environment);

        if (monitor is null)
        {
            // The project may be gone by now
            if (!await dbContext.Projects.AnyAsync(p => p.Id == projectId)) return null;
            if (await dbContext.CronMonitors.CountAsync(m => m.ProjectId == projectId) >= MaxMonitorsPerProject)
            {
                logger.LogWarning("Project {ProjectId} has too many scheduled jobs to add {Slug}", projectId, update.Slug);
                return null;
            }

            monitor = new CronMonitor { ProjectId = projectId, Slug = update.Slug, Environment = update.Environment, CreatedAt = receivedAt };
            dbContext.CronMonitors.Add(monitor);
        }

        if (update.Schedule is { } schedule)
        {
            var changed = (monitor.ScheduleType, monitor.Schedule, monitor.TimeZone) != (schedule.Type, schedule.Schedule, schedule.TimeZone);
            monitor.ScheduleType = schedule.Type;
            monitor.Schedule = schedule.Schedule;
            monitor.TimeZone = schedule.TimeZone;
            monitor.MarginMinutes = schedule.MarginMinutes ?? CronMonitor.DefaultMarginMinutes;
            monitor.MaxRuntimeMinutes = schedule.MaxRuntimeMinutes ?? CronMonitor.DefaultMaxRuntimeMinutes;
            monitor.FailureThreshold = schedule.FailureThreshold ?? 1;
            monitor.RecoveryThreshold = schedule.RecoveryThreshold ?? 1;
            if (changed) monitor.NextExpectedAt = Next(monitor, receivedAt);
        }

        if (dbContext.Entry(monitor).State == EntityState.Added)
            await dbContext.SaveChangesAsync();
        return monitor;
    }

    private Task<CronCheckIn?> FindCheckInAsync(int monitorId, CheckInUpdate update)
    {
        var checkIns = dbContext.CronCheckIns.AsTracking().Where(c => c.MonitorId == monitorId);
        if (update.CheckInId is { } id) return checkIns.FirstOrDefaultAsync(c => c.CheckInId == id);

        return update.Status == CheckInStatus.InProgress
            ? Task.FromResult<CronCheckIn?>(null)
            : checkIns.Where(c => c.Status == CheckInStatus.InProgress).OrderByDescending(c => c.StartedAt).FirstOrDefaultAsync();
    }

    /// <summary>Adds a run, or takes the place of the one that was missed when it only starts late.</summary>
    private async Task<CronCheckIn> StartAsync(CronMonitor monitor, DateTime startedAt)
    {
        var next = monitor.NextExpectedAt;
        var isNextRun = next is null || startedAt >= next - Tolerance;
        if (!isNextRun)
        {
            var latest = await dbContext.CronCheckIns.AsTracking()
                .Where(c => c.MonitorId == monitor.Id)
                .OrderByDescending(c => c.StartedAt).ThenByDescending(c => c.Id)
                .FirstOrDefaultAsync();
            if (latest is { Status: CheckInStatus.Missed } && latest.ExpectedAt <= startedAt)
            {
                latest.StartedAt = startedAt;
                latest.IsLate = true;
                // It counted as failed for not starting, and now its result counts
                latest.Status = CheckInStatus.InProgress;
                monitor.FailuresInARow = Math.Max(0, monitor.FailuresInARow - 1);
                if (monitor.ScheduleType == CronScheduleType.Interval)
                    monitor.NextExpectedAt = Next(monitor, startedAt);
                return latest;
            }
        }

        var checkIn = new CronCheckIn
        {
            MonitorId = monitor.Id,
            StartedAt = startedAt,
            ExpectedAt = isNextRun ? next : null,
            IsLate = next is not null && startedAt > next.Value.AddMinutes(monitor.MarginMinutes),
        };
        dbContext.CronCheckIns.Add(checkIn);

        // A run just before its time would otherwise be followed by the same time once more
        monitor.NextExpectedAt = Next(monitor, monitor.ScheduleType == CronScheduleType.Crontab && isNextRun && next > startedAt ? next.Value : startedAt);
        return checkIn;
    }

    private static bool HasFailed(CheckInStatus status) => status is not (CheckInStatus.InProgress or CheckInStatus.Ok);

    /// <summary>Counts how a run ended, and returns whether it is one to alert about.</summary>
    private static bool ApplyResult(CronMonitor monitor, CronCheckIn checkIn)
    {
        switch (checkIn.Status)
        {
            case CheckInStatus.InProgress:
                return false;

            case CheckInStatus.Ok:
                monitor.FailuresInARow = 0;
                monitor.SuccessesInARow++;
                if (monitor.Status != CronMonitorStatus.Failing || monitor.SuccessesInARow >= monitor.RecoveryThreshold)
                {
                    monitor.Status = CronMonitorStatus.Ok;
                    monitor.FailingSince = null;
                }
                return false;

            default:
                monitor.SuccessesInARow = 0;
                monitor.FailuresInARow++;
                monitor.FailingSince ??= checkIn.StartedAt;
                if (monitor.Status != CronMonitorStatus.Failing && monitor.FailuresInARow < monitor.FailureThreshold) return false;

                monitor.Status = CronMonitorStatus.Failing;
                return true;
        }
    }

    private static DateTime? Next(CronMonitor monitor, DateTime after) =>
        CronSchedule.Next(monitor.ScheduleType, monitor.Schedule, monitor.TimeZone, after);
}
