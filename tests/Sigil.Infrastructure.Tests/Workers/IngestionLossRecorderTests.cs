using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Workers;

[Collection(DbCollection)]
public class IngestionLossRecorderTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Now = new(2026, 5, 20, 12, 34, 56, DateTimeKind.Utc);
    private static readonly DateTime Hour = new(2026, 5, 20, 12, 0, 0, DateTimeKind.Utc);

    private bool _databaseFails;

    private IngestionLossRecorder Create()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(Now);
        var services = new ServiceCollection()
            .AddScoped(_ => _databaseFails ? throw new InvalidOperationException("Unreachable") : TestHelper.CreateContext(fixture.ConnectionString))
            .BuildServiceProvider();
        return new IngestionLossRecorder(services, clock, NullLogger<IngestionLossRecorder>.Instance);
    }

    private async Task<List<(DateTime Hour, IngestionLossReason Reason, int Count)>> StoredAsync(int projectId)
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var losses = await ctx.IngestionLosses.Where(l => l.ProjectId == projectId).OrderBy(l => l.Reason).ToListAsync();
        return losses.Select(l => (l.Hour, l.Reason, l.Count)).ToList();
    }

    private async Task<int> AddProjectAsync()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        return (await TestHelper.CreateProjectAsync(ctx)).Id;
    }

    [Fact]
    public async Task Flush_AddsToWhatIsStoredForTheHour()
    {
        var project = await AddProjectAsync();
        var recorder = Create();

        recorder.Record(project, IngestionLossReason.RateLimited);
        recorder.Record(project, IngestionLossReason.RateLimited);
        await recorder.FlushAsync();
        recorder.Record(project, IngestionLossReason.RateLimited);
        await recorder.FlushAsync();
        await recorder.FlushAsync();

        (await StoredAsync(project)).Should().Equal((Hour, IngestionLossReason.RateLimited, 3));
    }

    [Fact]
    public async Task Flush_ThatFails_IsMadeUpForByTheNext()
    {
        var project = await AddProjectAsync();
        var recorder = Create();
        recorder.Record(project, IngestionLossReason.QueueFull);

        _databaseFails = true;
        await recorder.FlushAsync();
        _databaseFails = false;
        await recorder.FlushAsync();

        (await StoredAsync(project)).Should().Equal((Hour, IngestionLossReason.QueueFull, 1));
    }

    [Fact]
    public async Task Flush_SkipsAProjectThatIsGone()
    {
        var project = await AddProjectAsync();
        var recorder = Create();
        recorder.Record(int.MaxValue, IngestionLossReason.QueueFull);
        recorder.Record(project, IngestionLossReason.QueueFull);

        await recorder.FlushAsync();

        (await StoredAsync(project)).Should().ContainSingle();
    }
}
