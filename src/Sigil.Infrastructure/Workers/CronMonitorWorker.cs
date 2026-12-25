using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Workers;

/// <summary>
/// Stores what scheduled jobs report, in the order it arrived, and looks for runs that did not happen in between. One
/// worker does both, so a run cannot count as missed while its report is being stored.
/// </summary>
internal class CronMonitorWorker(IServiceScopeFactory scopes, IDateTime dateTime, ILogger<CronMonitorWorker> logger) : IWorker, ICheckInRecorder
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);
    private const int MaxPending = 10_000;
    private const int Attempts = 3;

    private readonly Channel<(int ProjectId, CheckInUpdate Update, DateTime ReceivedAt)> _channel =
        Channel.CreateBounded<(int, CheckInUpdate, DateTime)>(new BoundedChannelOptions(MaxPending) { SingleReader = true });

    private readonly DateTime _listeningSince = dateTime.UtcNow;

    public bool Record(int projectId, CheckInUpdate update) => _channel.Writer.TryWrite((projectId, update, dateTime.UtcNow));

    public async Task RunAsync(CancellationToken stoppingToken = default)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Reports that already arrived come first, as they may be the ones that look missing
            for (var pending = _channel.Reader.Count; pending > 0 && _channel.Reader.TryRead(out var item); pending--)
                await StoreAsync(item, stoppingToken);

            await CheckAsync(stoppingToken);

            using var interval = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            interval.CancelAfter(CheckInterval);
            try
            {
                await foreach (var item in _channel.Reader.ReadAllAsync(interval.Token))
                    await StoreAsync(item, stoppingToken);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                // Time to look for missing runs again
            }
        }
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CronMonitorTracker>().CheckAsync(_listeningSince, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not check the scheduled jobs");
        }
    }

    private async Task StoreAsync((int ProjectId, CheckInUpdate Update, DateTime ReceivedAt) item, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<CronMonitorTracker>().RecordAsync(item.ProjectId, item.Update, item.ReceivedAt);
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not store a check-in of {Slug} in project {ProjectId}, attempt {Attempt}", item.Update.Slug, item.ProjectId, attempt);
                if (attempt < Attempts) await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}
