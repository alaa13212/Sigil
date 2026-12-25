using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

internal class RawEnvelopeService(SigilDbContext context, IDateTime dateTime, ISigilMetrics metrics, IIngestionLossRecorder losses, ILogger<RawEnvelopeService> logger) : IRawEnvelopeService
{
    public async Task StoreAsync(int projectId, string rawData, DateTime receivedAt)
    {
        context.RawEnvelopes.Add(NewEnvelope(projectId, rawData, receivedAt));
        await context.SaveChangesAsync();
    }

    public async Task<int> BulkStoreAsync(IEnumerable<(int ProjectId, string RawData, DateTime ReceivedAt)> items)
    {
        var envelopes = items.Select(i => NewEnvelope(i.ProjectId, i.RawData, i.ReceivedAt)).ToList();
        context.RawEnvelopes.AddRange(envelopes);

        try
        {
            await context.SaveChangesAsync();
            return envelopes.Count;
        }
        catch (DbUpdateException ex) when (IsRefused(ex))
        {
            logger.LogWarning(ex, "Storing {Count} envelopes together failed, storing them one by one", envelopes.Count);
            context.ChangeTracker.Clear();
        }

        int stored = 0;
        foreach (var envelope in envelopes)
        {
            try
            {
                context.RawEnvelopes.Add(envelope);
                await context.SaveChangesAsync();
                stored++;
            }
            catch (DbUpdateException ex) when (IsRefused(ex))
            {
                losses.Record(envelope.ProjectId, IngestionLossReason.NotStorable);
                logger.LogError(ex, "Dropped an envelope of project {ProjectId} that cannot be stored", envelope.ProjectId);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        }

        metrics.RecordEventsDropped(envelopes.Count - stored);
        return stored;
    }

    /// <summary>Whether the database refused the data itself, rather than being unavailable.</summary>
    private static bool IsRefused(DbUpdateException exception) =>
        exception.InnerException is PostgresException { IsTransient: false };

    public async Task<List<RawEnvelope>> FetchUnprocessedAsync(int batchSize)
    {
        return await context.RawEnvelopes
            .Where(e => e.Error == null)
            .OrderBy(e => e.ReceivedAt)
            .Take(batchSize)
            .ToListAsync();
    }

    public async Task DeleteAsync(IEnumerable<long> ids)
    {
        var idList = ids.ToList();
        await context.RawEnvelopes
            .Where(e => idList.Contains(e.Id))
            .ExecuteDeleteAsync();
    }

    public async Task<int> RetryFailedAsync(IEnumerable<long>? ids = null)
    {
        var idList = ids?.ToList();
        var query = context.RawEnvelopes.Where(e => e.Error != null);

        if (idList is { Count: > 0 })
            query = query.Where(e => idList.Contains(e.Id));

        return await query.ExecuteUpdateAsync(s => s
            .SetProperty(e => e.Error, (string?)null)
            .SetProperty(e => e.ProcessedAt, (DateTime?)null));
    }

    public Task<int> RetryFailureGroupAsync(int projectId, string error) =>
        context.RawEnvelopes
            .Where(e => e.ProjectId == projectId && e.Error == error)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Error, (string?)null)
                .SetProperty(e => e.ProcessedAt, (DateTime?)null));

    public async Task BulkMarkFailedAsync(IEnumerable<(long Id, string Error)> failures)
    {
        var failureList = failures.ToList();
        if (failureList.Count == 0) return;

        var ids = failureList.Select(f => f.Id).ToList();
        var errorById = failureList.ToDictionary(f => f.Id, f => f.Error);

        var entities = await context.RawEnvelopes
            .Where(e => ids.Contains(e.Id))
            .AsTracking()
            .ToListAsync();

        var now = dateTime.UtcNow;
        foreach (var entity in entities)
        {
            entity.ProcessedAt = now;
            entity.Error = errorById[entity.Id];
        }

        await context.SaveChangesAsync();
    }

    private static RawEnvelope NewEnvelope(int projectId, string rawData, DateTime receivedAt) =>
        new() { ProjectId = projectId, RawData = rawData, ReceivedAt = receivedAt };
}
