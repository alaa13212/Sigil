using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Domain.Interfaces;
using Sigil.Application.Interfaces;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Workers;

public class WorkersHostTests
{
    /// <summary>Lets the host's waiting time pass when the test says so.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly TaskCompletionSource<Action> _timer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task PassAsync() => (await _timer.Task.WaitAsync(TimeSpan.FromSeconds(10)))();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timer.TrySetResult(() => callback(state));
            return Substitute.For<ITimer>();
        }
    }

    [Fact]
    public async Task Start_StoresEventsButProcessesThemOnlyAfterMigrations()
    {
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.GetPendingMigrationsAsync().Returns(_ => ["pending"], _ => []);
        await using var provider = new ServiceCollection().AddScoped(_ => migrator).BuildServiceProvider();

        var ingestionStarted = new TaskCompletionSource();
        var ingestion = Substitute.For<IEventIngestionWorker, IWorker>();
        ((IWorker)ingestion).RunAsync(Arg.Any<CancellationToken>()).Returns(_ => { ingestionStarted.SetResult(); return Task.CompletedTask; });
        var digestionStarted = new TaskCompletionSource();
        var digestion = Substitute.For<IWorker>();
        digestion.RunAsync(Arg.Any<CancellationToken>()).Returns(_ => { digestionStarted.SetResult(); return Task.CompletedTask; });

        var time = new ManualTime();
        var host = new WorkersHost([(IWorker)ingestion, digestion], provider.GetRequiredService<IServiceScopeFactory>(), time,
            NullLogger<WorkersHost>.Instance);

        await host.StartAsync(CancellationToken.None);

        await ingestionStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        digestionStarted.Task.IsCompleted.Should().BeFalse();

        await time.PassAsync();
        await digestionStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await host.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Stop_DoesNotWaitForMigrations()
    {
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.GetPendingMigrationsAsync().Returns(["pending"]);
        await using var provider = new ServiceCollection().AddScoped(_ => migrator).BuildServiceProvider();
        var worker = Substitute.For<IWorker>();
        var host = new WorkersHost([worker], provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<WorkersHost>.Instance);

        await host.StartAsync(CancellationToken.None);
        await host.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        await worker.DidNotReceive().RunAsync(Arg.Any<CancellationToken>());
    }
}
