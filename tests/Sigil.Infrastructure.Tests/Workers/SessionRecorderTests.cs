using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Workers;

[Collection(DbCollection)]
public class SessionRecorderTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Now = new(2026, 5, 20, 12, 34, 56, DateTimeKind.Utc);
    private static readonly DateTime Hour = new(2026, 5, 20, 12, 0, 0, DateTimeKind.Utc);

    private bool _databaseFails;

    private SessionRecorder Create()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(Now);
        var services = new ServiceCollection()
            .AddScoped(_ => _databaseFails ? throw new InvalidOperationException("Unreachable") : TestHelper.CreateContext(fixture.ConnectionString))
            .AddScoped(_ => Substitute.For<IReleaseCache>())
            .AddScoped<IReleaseService, ReleaseService>()
            .BuildServiceProvider();
        return new SessionRecorder(services, clock, NullLogger<SessionRecorder>.Instance);
    }

    private async Task<int> AddProjectAsync()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        return (await TestHelper.CreateProjectAsync(ctx)).Id;
    }

    private static SessionUpdate Update(string release = "app@1.0.0", string environment = "production", DateTime? startedAt = null,
        string? user = null, int started = 1, int crashed = 0, int unhandled = 0) =>
        new(release, environment, startedAt ?? Now, user, started, crashed, unhandled);

    private async Task<List<ReleaseSessions>> StoredAsync(int projectId)
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        return await ctx.ReleaseSessions.Include(s => s.Release).Where(s => s.Release!.ProjectId == projectId)
            .OrderBy(s => s.Hour).ThenBy(s => s.Environment).ToListAsync();
    }

    [Fact]
    public async Task Flush_AddsToTheTotalsOfTheHourAndTheEnvironment()
    {
        var project = await AddProjectAsync();
        var recorder = Create();

        recorder.Record(project, [Update(), Update(started: 0, crashed: 1), Update(environment: "")]);
        await recorder.FlushAsync();
        recorder.Record(project, [Update(started: 3, unhandled: 2), Update(startedAt: Now.AddHours(-1))]);
        await recorder.FlushAsync();
        await recorder.FlushAsync();

        (await StoredAsync(project)).Select(s => (s.Hour, s.Environment, s.Started, s.Crashed, s.Unhandled)).Should().Equal(
            (Hour.AddHours(-1), "production", 1, 0, 0),
            (Hour, "", 1, 0, 0),
            (Hour, "production", 4, 1, 2));
    }

    [Fact]
    public async Task Flush_CreatesTheReleaseAsOfItsFirstSession()
    {
        var project = await AddProjectAsync();
        var recorder = Create();

        recorder.Record(project, [Update(startedAt: Now.AddMinutes(-1)), Update(startedAt: Now.AddMinutes(-5))]);
        await recorder.FlushAsync();

        var release = (await StoredAsync(project)).Single().Release!;
        release.FirstSeenAt.Should().Be(Now.AddMinutes(-5));
        release.SemanticVersion.Should().Be("1.0.0");
    }

    [Fact]
    public async Task Record_CountsAStartWithAWrongClockNow()
    {
        var project = await AddProjectAsync();
        var recorder = Create();

        recorder.Record(project, [Update(startedAt: Now.AddDays(3)), Update(startedAt: DateTime.UnixEpoch)]);
        await recorder.FlushAsync();

        (await StoredAsync(project)).Should().ContainSingle().Which.Should().Match<ReleaseSessions>(s => s.Hour == Hour && s.Started == 2);
    }

    [Fact]
    public async Task Flush_KeepsAUserOnce_AndRemembersTheCrash()
    {
        var project = await AddProjectAsync();
        var recorder = Create();

        recorder.Record(project, [Update(user: "ann"), Update(user: "bob"), Update(user: "ann", started: 0, crashed: 1)]);
        await recorder.FlushAsync();
        recorder.Record(project, [Update(user: "ann")]);
        await recorder.FlushAsync();

        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        (await ctx.ReleaseUsers.Where(u => u.Release!.ProjectId == project).Select(u => u.Crashed).ToListAsync())
            .Should().BeEquivalentTo([true, false]);
    }

    [Fact]
    public async Task Flush_ThatFails_IsMadeUpForByTheNext()
    {
        var project = await AddProjectAsync();
        var recorder = Create();
        recorder.Record(project, [Update(user: "ann")]);

        _databaseFails = true;
        await recorder.FlushAsync();
        _databaseFails = false;
        recorder.Record(project, [Update(user: "ann")]);
        await recorder.FlushAsync();

        (await StoredAsync(project)).Should().ContainSingle().Which.Started.Should().Be(2);
    }

    [Fact]
    public async Task Flush_SkipsAProjectThatIsGone()
    {
        var project = await AddProjectAsync();
        var recorder = Create();
        recorder.Record(int.MaxValue, [Update()]);
        recorder.Record(project, [Update()]);

        await recorder.FlushAsync();

        (await StoredAsync(project)).Should().ContainSingle();
    }
}
