using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Workers;

/// <summary>Opens issues again whose time of being ignored is over. The other limits are checked when events arrive.</summary>
internal class IgnoreExpiryWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<IgnoreExpiryWorker> logger) : IWorker
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    public async Task RunAsync(CancellationToken stoppingToken = default)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IssueIgnoreLimits>().ReopenExpiredAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not open the issues whose time of being ignored is over");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
