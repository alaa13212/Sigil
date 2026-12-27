using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Workers;

/// <summary>Counts turned away requests in memory and stores the counts every few seconds, so that a flood costs one write.</summary>
internal class IngestionLossRecorder(IServiceProvider services, IDateTime dateTime, ILogger<IngestionLossRecorder> logger)
    : BackgroundService, IIngestionLossRecorder
{
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private Dictionary<(int ProjectId, DateTime Hour, IngestionLossReason Reason), int> _counts = [];

    public void Record(int projectId, IngestionLossReason reason, int count = 1)
    {
        var now = dateTime.UtcNow;
        Add((projectId, new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc), reason), count);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(FlushInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await FlushAsync();
        }
        catch (OperationCanceledException)
        {
            // What was counted since the last write is stored on the way out
        }

        await FlushAsync();
    }

    internal async Task FlushAsync()
    {
        Dictionary<(int ProjectId, DateTime Hour, IngestionLossReason Reason), int> counts;
        lock (_lock)
        {
            if (_counts.Count == 0) return;
            (counts, _counts) = (_counts, []);
        }

        try
        {
            using var scope = services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            foreach (var (key, count) in counts.ToList())
            {
                // The project may be gone by now
                await dbContext.Database.ExecuteSqlAsync(
                    $"""
                     INSERT INTO "IngestionLosses" ("ProjectId", "Hour", "Reason", "Count")
                     SELECT "Id", {key.Hour}, {(int)key.Reason}, {count} FROM "Projects" WHERE "Id" = {key.ProjectId}
                     ON CONFLICT ("ProjectId", "Hour", "Reason") DO UPDATE SET "Count" = LEAST("IngestionLosses"."Count"::bigint + EXCLUDED."Count", {int.MaxValue})::integer
                     """);
                counts.Remove(key);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not store how many requests were turned away. The next attempt includes them.");
            foreach (var (key, count) in counts)
                Add(key, count);
        }
    }

    private void Add((int ProjectId, DateTime Hour, IngestionLossReason Reason) key, int count)
    {
        lock (_lock)
            _counts[key] = (int)Math.Min(int.MaxValue, (long)_counts.GetValueOrDefault(key) + count);
    }
}
