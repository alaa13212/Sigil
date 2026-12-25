using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Uploads;

namespace Sigil.Infrastructure.Workers;

internal class RetentionWorker(IServiceProvider services, IAppConfigService appConfig, IProjectConfigService projectConfig, IDateTime dateTime, ILogger<RetentionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan IngestionLossMaxAge = TimeSpan.FromDays(30);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Stagger startup to avoid competing with digestion
        await Task.Delay(TimeSpan.FromMinutes(2), ct);

        logger.LogInformation(
            "Retention baseline: events older than {MaxAgeDays} days are deleted, the oldest events beyond {MaxEvents} are deleted, the sweep runs every {IntervalMinutes} minutes and failed envelopes are kept for {FailedEnvelopeDays} days.",
            appConfig.RetentionDefaultMaxAgeDays,
            appConfig.RetentionDefaultMaxEvents,
            appConfig.RetentionCheckIntervalMinutes,
            appConfig.RetentionFailedEnvelopeMaxAgeDays);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await EnforceRetentionAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "RetentionWorker encountered an error");
            }

            try
            {
                int intervalMinutes = appConfig.RetentionCheckIntervalMinutes;
                await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }

    private async Task EnforceRetentionAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SigilDbContext>();

        await CleanFailedEnvelopesAsync(dbContext, ct);
        await CleanExpiredSharedLinksAsync(dbContext, ct);
        await CleanIngestionLossesAsync(dbContext, ct);

        var projects = await dbContext.Projects.Select(p => p.Id).ToListAsync(ct);
        foreach (var projectId in projects)
        {
            ct.ThrowIfCancellationRequested();
            await EnforceAgeRetentionAsync(dbContext, projectId, ct);
            await EnforceCountRetentionAsync(dbContext, projectId, ct);

            logger.LogDebug(
                "Retention policy for project {ProjectId}: events older than {MaxAgeDays} days are deleted and the oldest events beyond {MaxEvents} are deleted.",
                projectId,
                projectConfig.RetentionMaxAgeDays(projectId) ?? appConfig.RetentionDefaultMaxAgeDays,
                projectConfig.RetentionMaxEventCount(projectId) ?? appConfig.RetentionDefaultMaxEvents);
        }

        // Last, as the events they belonged to are gone only now
        await scope.ServiceProvider.GetRequiredService<AttachmentService>().DeleteOrphansAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ChunkStore>().DeleteOldAsync(ct);
        await scope.ServiceProvider.GetRequiredService<DebugFileService>().DeleteOrphansAsync(ct);
    }

    private Task CleanIngestionLossesAsync(SigilDbContext dbContext, CancellationToken ct)
    {
        var cutoff = dateTime.UtcNow - IngestionLossMaxAge;
        return dbContext.IngestionLosses.Where(l => l.Hour < cutoff).ExecuteDeleteAsync(ct);
    }

    private async Task CleanExpiredSharedLinksAsync(SigilDbContext dbContext, CancellationToken ct)
    {
        var deleted = await dbContext.SharedIssueLinks
            .Where(l => l.ExpiresAt < dateTime.UtcNow)
            .ExecuteDeleteAsync(ct);

        // Stryker disable once Equality,Negate,Statement,String : logging guard; observational only
        if (deleted > 0)
            logger.LogInformation("Deleted {Count} expired shared issue links", deleted);
    }

    private async Task CleanFailedEnvelopesAsync(SigilDbContext dbContext, CancellationToken ct)
    {
        var failedMaxAgeDays = appConfig.RetentionFailedEnvelopeMaxAgeDays;
        var cutoff = dateTime.UtcNow.AddDays(-failedMaxAgeDays);

        var deleted = await dbContext.RawEnvelopes
            .Where(r => r.Error != null && r.ReceivedAt < cutoff)
            .ExecuteDeleteAsync(ct);

        // Stryker disable once Equality,Negate,Statement,String : logging guard; observational only
        if (deleted > 0)
            logger.LogInformation("Deleted {Count} failed envelopes older than {Days} days", deleted, failedMaxAgeDays);
    }

    private async Task EnforceAgeRetentionAsync(SigilDbContext dbContext, int projectId, CancellationToken ct)
    {
        var maxAgeDays = projectConfig.RetentionMaxAgeDays(projectId) ?? appConfig.RetentionDefaultMaxAgeDays;
        var cutoff = dateTime.UtcNow.AddDays(-maxAgeDays);

        var deleted = await dbContext.Events
            .Where(e => e.ProjectId == projectId && e.Timestamp < cutoff)
            .ExecuteDeleteAsync(ct);

        await dbContext.ReleaseSessions.Where(s => s.Release!.ProjectId == projectId && s.Hour < cutoff).ExecuteDeleteAsync(ct);
        await dbContext.ReleaseUsers.Where(u => u.Release!.ProjectId == projectId && u.LastSeenAt < cutoff).ExecuteDeleteAsync(ct);

        await dbContext.CronCheckIns.Where(c => c.Monitor!.ProjectId == projectId && c.StartedAt < cutoff).ExecuteDeleteAsync(ct);

        // Stryker disable once Equality,Negate,Statement,String : logging guard; observational only
        if (deleted > 0)
            logger.LogInformation("Deleted {Count} events older than {Days} days for project {ProjectId}", deleted, maxAgeDays, projectId);
    }

    private async Task EnforceCountRetentionAsync(SigilDbContext dbContext, int projectId, CancellationToken ct)
    {
        var maxEvents = projectConfig.RetentionMaxEventCount(projectId) ?? appConfig.RetentionDefaultMaxEvents;
        var totalEvents = await dbContext.Events.CountAsync(e => e.ProjectId == projectId, ct);
        if (totalEvents <= maxEvents)
            return;

        var excess = totalEvents - maxEvents;
        var oldestIds = await dbContext.Events
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.Timestamp)
            .Take(excess)
            .Select(e => e.Id)
            .ToListAsync(ct);

        var deleted = await dbContext.Events
            .Where(e => oldestIds.Contains(e.Id))
            .ExecuteDeleteAsync(ct);

        // Stryker disable once Equality,Negate,Statement,String : logging guard; observational only
        if (deleted > 0)
            logger.LogInformation("Deleted {Count} excess events for project {ProjectId} (limit: {Max})", deleted, projectId, maxEvents);
    }
}
