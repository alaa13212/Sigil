using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Alerts;
using Sigil.Application.Services;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

/// <summary>What monitors make of the reports of scheduled jobs, and of reports that do not come.</summary>
[Collection(DbCollection)]
public class CronMonitorTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CheckInSchedule Hourly = new(CronScheduleType.Crontab, "0 * * * *", null, 5, 10, null, null);

    private sealed class Scene(string connectionString, int projectId)
    {
        public DateTime Time { get; set; } = Now;
        public DateTime ListeningSince { get; set; } = Now.AddDays(-1);
        public List<CheckInStatus> Alerts { get; } = [];
        public int ProjectId => projectId;

        private async Task WithTrackerAsync(Func<CronMonitorTracker, Task> run)
        {
            await using var ctx = TestHelper.CreateContext(connectionString);
            var clock = Substitute.For<IDateTime>();
            clock.UtcNow.Returns(_ => Time);
            var alerts = Substitute.For<IAlertEvaluationService>();
            alerts.EvaluateMonitorAsync(Arg.Any<CronMonitor>(), Arg.Do<CronCheckIn>(c => Alerts.Add(c.Status))).Returns(Task.CompletedTask);
            await run(new CronMonitorTracker(ctx, clock, alerts, NullLogger<CronMonitorTracker>.Instance));
        }

        public Task ReportAsync(CheckInStatus status, Guid? id = null, CheckInSchedule? schedule = null, double? duration = null, string slug = "job", string environment = "production") =>
            WithTrackerAsync(t => t.RecordAsync(projectId, new CheckInUpdate(id, slug, environment, status, duration, null, schedule), Time));

        // The tests share one database, so a check may also find the jobs of other tests
        public Task CheckAsync() => WithTrackerAsync(t => t.CheckAsync(ListeningSince));

        public async Task<CronMonitor> MonitorAsync()
        {
            await using var ctx = TestHelper.CreateContext(connectionString);
            return await ctx.CronMonitors.Include(m => m.CheckIns.OrderBy(c => c.StartedAt).ThenBy(c => c.Id)).SingleAsync(m => m.ProjectId == projectId);
        }

        public async Task<List<CheckInStatus>> RunsAsync() => (await MonitorAsync()).CheckIns.Select(c => c.Status).ToList();
    }

    private async Task<Scene> ArrangeAsync()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        await ctx.CronMonitors.ExecuteDeleteAsync();
        return new Scene(fixture.ConnectionString, (await TestHelper.CreateProjectAsync(ctx)).Id);
    }

    [Fact]
    public async Task ARun_CreatesTheMonitor_AndExpectsTheNextOne()
    {
        var scene = await ArrangeAsync();
        var run = Guid.NewGuid();

        await scene.ReportAsync(CheckInStatus.InProgress, run, Hourly);
        (await scene.MonitorAsync()).Status.Should().Be(CronMonitorStatus.Waiting);
        scene.Time = Now.AddMinutes(2);
        await scene.ReportAsync(CheckInStatus.Ok, run, Hourly);
        await scene.ReportAsync(CheckInStatus.Ok, run, Hourly);

        var monitor = await scene.MonitorAsync();
        monitor.Status.Should().Be(CronMonitorStatus.Ok);
        monitor.SuccessesInARow.Should().Be(1, "a report that arrives twice is one run");
        monitor.NextExpectedAt.Should().Be(Now.AddHours(1));
        monitor.MarginMinutes.Should().Be(5);
        var checkIn = monitor.CheckIns.Should().ContainSingle().Subject;
        checkIn.StartedAt.Should().Be(Now);
        checkIn.DurationSeconds.Should().Be(120);
        checkIn.IsLate.Should().BeFalse();
    }

    [Fact]
    public async Task AJobThatDoesNotStart_IsMissedOnce_AndFineAgainWithTheNextRun()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Ok, schedule: Hourly);

        scene.Time = Now.AddMinutes(64);
        await scene.CheckAsync();
        scene.Alerts.Should().BeEmpty("the job may still start late");

        scene.Time = Now.AddMinutes(66);
        await scene.CheckAsync();
        await scene.CheckAsync();
        scene.Alerts.Should().Equal(CheckInStatus.Missed);
        var monitor = await scene.MonitorAsync();
        monitor.Status.Should().Be(CronMonitorStatus.Failing);
        monitor.FailingSince.Should().Be(Now.AddHours(1));

        scene.Time = Now.AddHours(2);
        await scene.ReportAsync(CheckInStatus.Ok);
        monitor = await scene.MonitorAsync();
        monitor.Status.Should().Be(CronMonitorStatus.Ok);
        monitor.FailingSince.Should().BeNull();
        (await scene.RunsAsync()).Should().Equal(CheckInStatus.Ok, CheckInStatus.Missed, CheckInStatus.Ok);
    }

    [Fact]
    public async Task ALateRun_TakesThePlaceOfTheMissedOne()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Ok, schedule: Hourly);
        scene.Time = Now.AddMinutes(66);
        await scene.CheckAsync();

        scene.Time = Now.AddMinutes(80);
        await scene.ReportAsync(CheckInStatus.Ok, Guid.NewGuid());

        var late = (await scene.MonitorAsync()).CheckIns.Last();
        (await scene.RunsAsync()).Should().Equal(CheckInStatus.Ok, CheckInStatus.Ok);
        late.IsLate.Should().BeTrue();
        late.ExpectedAt.Should().Be(Now.AddHours(1));
        late.StartedAt.Should().Be(Now.AddMinutes(80));
    }

    [Fact]
    public async Task ARunThatDoesNotEnd_TimesOut_AndTakesALateResult()
    {
        var scene = await ArrangeAsync();
        var run = Guid.NewGuid();
        await scene.ReportAsync(CheckInStatus.InProgress, run, Hourly);

        scene.Time = Now.AddMinutes(11);
        await scene.CheckAsync();
        await scene.CheckAsync();
        scene.Alerts.Should().Equal(CheckInStatus.TimedOut);
        (await scene.RunsAsync()).Should().Equal(CheckInStatus.TimedOut);

        scene.Time = Now.AddMinutes(15);
        await scene.ReportAsync(CheckInStatus.Ok, run);
        (await scene.RunsAsync()).Should().Equal(CheckInStatus.Ok);
        (await scene.MonitorAsync()).Status.Should().Be(CronMonitorStatus.Ok);
    }

    [Fact]
    public async Task Thresholds_DecideWhenAJobIsFailingAndFineAgain()
    {
        var scene = await ArrangeAsync();
        var schedule = Hourly with { FailureThreshold = 2, RecoveryThreshold = 2 };

        async Task<CronMonitorStatus> RunAsync(CheckInStatus status)
        {
            scene.Time = scene.Time.AddHours(1);
            await scene.ReportAsync(status, schedule: schedule);
            return (await scene.MonitorAsync()).Status;
        }

        (await RunAsync(CheckInStatus.Error)).Should().Be(CronMonitorStatus.Waiting);
        scene.Alerts.Should().BeEmpty();
        (await RunAsync(CheckInStatus.Error)).Should().Be(CronMonitorStatus.Failing);
        scene.Alerts.Should().Equal(CheckInStatus.Error);
        (await scene.MonitorAsync()).FailingSince.Should().Be(Now.AddHours(1));
        (await RunAsync(CheckInStatus.Ok)).Should().Be(CronMonitorStatus.Failing);
        (await RunAsync(CheckInStatus.Ok)).Should().Be(CronMonitorStatus.Ok);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunThatFailsAfterItWasOverdue_CountsOnce(bool starts)
    {
        var scene = await ArrangeAsync();
        var run = Guid.NewGuid();
        await scene.ReportAsync(starts ? CheckInStatus.InProgress : CheckInStatus.Ok, starts ? run : null, Hourly with { FailureThreshold = 2 });
        scene.Time = Now.AddMinutes(starts ? 11 : 66);
        await scene.CheckAsync();
        (await scene.MonitorAsync()).FailuresInARow.Should().Be(1);

        scene.Time = scene.Time.AddMinutes(2);
        if (!starts) await scene.ReportAsync(CheckInStatus.InProgress, run);
        await scene.ReportAsync(CheckInStatus.Error, run);

        (await scene.RunsAsync()).Last().Should().Be(CheckInStatus.Error);
        (await scene.MonitorAsync()).FailuresInARow.Should().Be(1);
        scene.Alerts.Should().BeEmpty();
    }

    [Fact]
    public async Task ReportsLostWhileTheServerWasDown_AreNotMissed()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Ok, schedule: Hourly);

        scene.ListeningSince = scene.Time = Now.AddHours(5).AddMinutes(30);
        await scene.CheckAsync();

        scene.Alerts.Should().BeEmpty();
        (await scene.RunsAsync()).Should().Equal(CheckInStatus.Ok);
        (await scene.MonitorAsync()).NextExpectedAt.Should().Be(Now.AddHours(6));
    }

    [Fact]
    public async Task AnInterval_CountsFromTheLastRun()
    {
        var scene = await ArrangeAsync();
        var schedule = new CheckInSchedule(CronScheduleType.Interval, "30 minute", null, null, null, null, null);
        await scene.ReportAsync(CheckInStatus.Ok, schedule: schedule);
        scene.Time = Now.AddMinutes(29);
        await scene.ReportAsync(CheckInStatus.Ok, schedule: schedule);

        (await scene.MonitorAsync()).NextExpectedAt.Should().Be(Now.AddMinutes(59));
    }

    [Fact]
    public async Task ARunASecondEarly_IsTheOneExpected()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Ok, schedule: Hourly);
        scene.Time = Now.AddHours(1).AddSeconds(-1);
        await scene.ReportAsync(CheckInStatus.Ok);

        (await scene.MonitorAsync()).NextExpectedAt.Should().Be(Now.AddHours(2));
    }

    [Fact]
    public async Task EnvironmentsHaveTheirOwnMonitor_AndTheServiceListsFailingOnesFirst()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Ok, slug: "a");
        await scene.ReportAsync(CheckInStatus.Error, slug: "a", environment: "staging");
        await scene.ReportAsync(CheckInStatus.Error, slug: "b");

        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var service = new CronMonitorService(ctx);
        var monitors = await service.GetMonitorsAsync(scene.ProjectId);

        monitors.Select(m => (m.Slug, m.Environment)).Should().Equal(("a", "staging"), ("b", "production"), ("a", "production"));
        monitors[0].Recent.Should().ContainSingle(r => r.Status == CheckInStatus.Error);
        (await service.GetCheckInsAsync(scene.ProjectId, monitors[0].Id)).TotalCount.Should().Be(1);
        (await service.GetCheckInsAsync(scene.ProjectId + 1, monitors[0].Id)).TotalCount.Should().Be(0);
        (await service.GetMonitorAsync(scene.ProjectId + 1, monitors[0].Id)).Should().BeNull();
        (await service.DeleteAsync(scene.ProjectId + 1, monitors[0].Id)).Should().BeFalse();
        (await service.DeleteAsync(scene.ProjectId, monitors[0].Id)).Should().BeTrue();
    }

    [Fact]
    public async Task AnAlert_IsSentOncePerCooldown_AndOnlyForItsEnvironment()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Error);
        var monitor = await scene.MonitorAsync();
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var channel = await TestHelper.CreateAlertChannelAsync(ctx);
        var rule = await TestHelper.CreateAlertRuleAsync(ctx, scene.ProjectId, channel.Id);
        rule.Trigger = AlertTrigger.MonitorFailure;
        rule.CooldownPeriod = TimeSpan.FromHours(1);
        rule.Conditions = [new AlertCondition("environment", "production")];
        ctx.Update(rule);
        await ctx.SaveChangesAsync();

        var sender = Substitute.For<IAlertSender>();
        sender.Channel.Returns(AlertChannelType.Webhook);
        sender.SendAsync(Arg.Any<AlertRule>(), Arg.Any<CronMonitor>(), Arg.Any<CronCheckIn>(), Arg.Any<string>()).Returns(true);
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(_ => scene.Time);
        var service = new AlertService(ctx, clock, [sender], Substitute.For<IAppConfigService>());
        var failure = monitor.CheckIns.Single();

        await service.EvaluateMonitorAsync(monitor, failure);
        await service.EvaluateMonitorAsync(monitor, failure);
        monitor.Environment = "staging";
        scene.Time = Now.AddHours(2);
        await service.EvaluateMonitorAsync(monitor, failure);

        await sender.Received(1).SendAsync(Arg.Any<AlertRule>(), Arg.Any<CronMonitor>(), Arg.Any<CronCheckIn>(), Arg.Is<string>(u => u.EndsWith($"/projects/{scene.ProjectId}/monitors/{monitor.Id}")));
        var history = await service.GetAlertHistoryAsync(scene.ProjectId);
        history.Items.Select(h => h.Status).Should().BeEquivalentTo([AlertDeliveryStatus.Sent, AlertDeliveryStatus.Throttled]);
        history.Items.Should().OnlyContain(h => h.MonitorId == monitor.Id && h.MonitorName == "job" && h.IssueId == null);
    }

    [Theory]
    [InlineData("0 3 * * *", "Europe/Berlin", "2026-03-11T02:00:00Z")]
    [InlineData("0 3 * * *", "Not/AZone", "2026-03-11T03:00:00Z")]
    [InlineData("@daily", null, "2026-03-11T00:00:00Z")]
    [InlineData("every day", null, null)]
    [InlineData("0 0 30 2 *", null, null)]
    public void Next_ReadsACrontab(string schedule, string? timeZone, string? expected) =>
        CronSchedule.Next(CronScheduleType.Crontab, schedule, timeZone, Now)
            .Should().Be(expected is null ? null : DateTime.Parse(expected, null, System.Globalization.DateTimeStyles.AdjustToUniversal));

    [Fact]
    public async Task Alert_KeepsChangesMadeToTheProjectWhileItIsSent()
    {
        var scene = await ArrangeAsync();
        await scene.ReportAsync(CheckInStatus.Error);
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var channel = await TestHelper.CreateAlertChannelAsync(ctx);
        var rule = await TestHelper.CreateAlertRuleAsync(ctx, scene.ProjectId, channel.Id);
        rule.Trigger = AlertTrigger.MonitorFailure;
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();
        var monitor = await ctx.CronMonitors.AsTracking().Include(m => m.CheckIns).SingleAsync(m => m.ProjectId == scene.ProjectId);
        string key = Guid.NewGuid().ToString("N");
        var sender = Substitute.For<IAlertSender>();
        sender.Channel.Returns(AlertChannelType.Webhook);
        sender.SendAsync(Arg.Any<AlertRule>(), Arg.Any<CronMonitor>(), Arg.Any<CronCheckIn>(), Arg.Any<string>()).Returns(_ =>
        {
            using var other = TestHelper.CreateContext(fixture.ConnectionString);
            other.Projects.Where(p => p.Id == scene.ProjectId).ExecuteUpdate(s => s.SetProperty(p => p.ApiKey, key));
            return true;
        });
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(Now);

        await new AlertService(ctx, clock, [sender], Substitute.For<IAppConfigService>()).EvaluateMonitorAsync(monitor, monitor.CheckIns.Single());

        await sender.ReceivedWithAnyArgs(1).SendAsync(default!, default(CronMonitor)!, default!, default!);
        await using var verify = TestHelper.CreateContext(fixture.ConnectionString);
        (await verify.Projects.SingleAsync(p => p.Id == scene.ProjectId)).ApiKey.Should().Be(key);
    }
}
