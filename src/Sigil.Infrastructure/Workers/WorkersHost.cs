using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sigil.Domain.Interfaces;
using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Workers;

internal class WorkersHost(
    IEnumerable<IWorker> workers,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<WorkersHost> logger) : IHostedService
{
    private static readonly TimeSpan MigrationCheckInterval = TimeSpan.FromSeconds(5);

    private readonly List<Task> _runningTasks = [];
    private readonly CancellationTokenSource _cts = new();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var migrated = WaitForMigrationsAsync();
        foreach (var worker in workers)
        {
            // Incoming events are always stored. Everything else would work on tables this version does not know yet,
            // and digestion drops the events it cannot save.
            var task = worker is IEventIngestionWorker ? RunWithRestartAsync(worker) : RunAfterAsync(migrated, worker);
            _runningTasks.Add(task);
        }

        return Task.CompletedTask;
    }

    private async Task RunAfterAsync(Task migrated, IWorker worker)
    {
        await migrated;
        await RunWithRestartAsync(worker);
    }

    /// <summary>An administrator applies migrations from the app, which can be long after it was started.</summary>
    private async Task WaitForMigrationsAsync()
    {
        var reported = false;
        while (true)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var pending = await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GetPendingMigrationsAsync();
                if (pending.Count == 0) return;

                if (!reported)
                    logger.LogWarning("{Count} database migrations are pending. Events are stored and processed after they are applied", pending.Count);
                reported = true;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not check for pending database migrations");
            }

            await Task.Delay(MigrationCheckInterval, time, _cts.Token);
        }
    }

    private async Task RunWithRestartAsync(IWorker worker)
    {
        var workerName = worker.GetType().Name;

        while (!_cts.Token.IsCancellationRequested)
        {
            try
            {
                await worker.RunAsync(_cts.Token);
                break; // Clean exit
            }
            catch (OperationCanceledException) when (_cts.Token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Worker {Worker} crashed unexpectedly. Restarting after delay", workerName);
                try { await Task.Delay(TimeSpan.FromSeconds(5), _cts.Token); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _cts.CancelAsync();

        try
        {
            await Task.WhenAll(_runningTasks);
        }
        catch (OperationCanceledException)
        {
            // Graceful shutdown
        }
    }
}
