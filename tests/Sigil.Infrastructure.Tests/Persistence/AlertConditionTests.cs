using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Alerts;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

/// <summary>Alert rules that look at the tags, the users or the change in number of the events.</summary>
[Collection(DbCollection)]
public class AlertConditionTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Scene(SigilDbContext ctx, Issue issue, AlertRule rule) : IAsyncDisposable
    {
        public DateTime Time { get; set; } = Now;
        public Issue Issue => issue;
        public int Sent { get; private set; }

        public AlertService Service()
        {
            var sender = Substitute.For<IAlertSender>();
            sender.Channel.Returns(AlertChannelType.Webhook);
            sender.SendAsync(Arg.Any<AlertRule>(), Arg.Any<Issue>(), Arg.Any<string>()).Returns(_ => { Sent++; return true; });
            var clock = Substitute.For<IDateTime>();
            clock.UtcNow.Returns(_ => Time);
            return new AlertService(ctx, clock, [sender], Substitute.For<IAppConfigService>());
        }

        public async Task<EventIdRange> AddEventsAsync(int count, DateTime at, string? environment = null, bool ofDifferentUsers = false)
        {
            var ids = new List<long>();
            for (var i = 0; i < count; i++)
            {
                var user = ofDifferentUsers ? (await TestHelper.CreateEventUserAsync(ctx, issue.ProjectId)).UniqueIdentifier : null;
                var evt = await TestHelper.CreateEventAsync(ctx, issue.ProjectId, issue.Id, at, userId: user);
                if (environment is not null) await TestHelper.TagEventAsync(ctx, evt.Id, "environment", environment);
                ids.Add(evt.Id);
            }
            return new EventIdRange(ids.Min(), ids.Max());
        }

        public AlertRule Rule => rule;
        public ValueTask DisposeAsync() => ctx.DisposeAsync();
    }

    private async Task<Scene> ArrangeAsync(AlertTrigger trigger, Action<AlertRule>? configure = null)
    {
        var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var project = await TestHelper.CreateProjectAsync(ctx);
        var channel = await TestHelper.CreateAlertChannelAsync(ctx);
        var rule = await TestHelper.CreateAlertRuleAsync(ctx, project.Id, channel.Id);
        rule.Trigger = trigger;
        configure?.Invoke(rule);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.FirstSeen = Now.AddDays(-30);
        ctx.Update(rule);
        ctx.Update(issue);
        await ctx.SaveChangesAsync();
        return new Scene(ctx, issue, rule);
    }

    private static List<AlertCondition> Environments(params string[] names) => names.Select(n => new AlertCondition("environment", n)).ToList();

    [Fact]
    public async Task NewIssue_WithACondition_FiresOnceWhenTheFirstMatchingEventArrives()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.NewIssue, r => { r.Conditions = Environments("Production"); r.CooldownPeriod = TimeSpan.Zero; });
        var service = scene.Service();

        await service.EvaluateNewIssueAsync(scene.Issue, isNew: true, await scene.AddEventsAsync(1, Now, "staging"));
        scene.Sent.Should().Be(0);

        await service.EvaluateNewIssueAsync(scene.Issue, isNew: false, await scene.AddEventsAsync(2, Now, "production"));
        scene.Sent.Should().Be(1);

        scene.Time = Now.AddDays(1);
        await service.EvaluateNewIssueAsync(scene.Issue, isNew: false, await scene.AddEventsAsync(1, Now, "production"));
        scene.Sent.Should().Be(1);
    }

    [Fact]
    public async Task NewIssue_WithoutConditions_FiresOnlyForANewIssue()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.NewIssue);

        await scene.Service().EvaluateNewIssueAsync(scene.Issue, isNew: false, await scene.AddEventsAsync(1, Now));

        scene.Sent.Should().Be(0);
    }

    [Theory]
    [InlineData("staging", 0)]
    [InlineData("production", 1)]
    public async Task Regression_WithACondition_LooksAtTheEventsThatJustArrived(string environment, int alerts)
    {
        await using var scene = await ArrangeAsync(AlertTrigger.IssueRegression, r => r.Conditions = Environments("production"));
        await scene.AddEventsAsync(1, Now.AddDays(-1), "production");
        scene.Issue.CameBackAt = DateTime.UtcNow;

        await scene.Service().EvaluateRegressionAsync(scene.Issue, newEvents: await scene.AddEventsAsync(1, Now, environment));

        scene.Sent.Should().Be(alerts);
    }

    [Fact]
    public async Task Regression_OpenedByAnotherEnvironment_StillAlertsOnceForTheFirstMatchingEvent()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.IssueRegression, r =>
        {
            r.Conditions = Environments("production");
            r.CooldownPeriod = TimeSpan.Zero;
        });
        await scene.AddEventsAsync(1, Now.AddDays(-1), "production");
        scene.Issue.CameBackAt = DateTime.UtcNow;
        var service = scene.Service();

        await service.EvaluateRegressionAsync(scene.Issue, cameBack: true, await scene.AddEventsAsync(1, Now, "staging"));
        scene.Sent.Should().Be(0);

        await service.EvaluateRegressionAsync(scene.Issue, cameBack: false, await scene.AddEventsAsync(1, Now, "production"));
        scene.Sent.Should().Be(1);

        scene.Time = Now.AddMinutes(1);
        await service.EvaluateRegressionAsync(scene.Issue, cameBack: false, await scene.AddEventsAsync(1, Now, "production"));
        scene.Sent.Should().Be(1);
    }

    [Fact]
    public async Task Regression_WithoutConditions_AlertsOnlyWhenTheIssueOpens()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.IssueRegression);
        scene.Issue.CameBackAt = DateTime.UtcNow;

        await scene.Service().EvaluateRegressionAsync(scene.Issue, cameBack: false, await scene.AddEventsAsync(1, Now));

        scene.Sent.Should().Be(0);
    }

    [Fact]
    public async Task Conditions_OfDifferentTagsMustAllMatch_AndValuesOfOneTagAreAlternatives()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.ThresholdExceeded, r =>
        {
            r.ThresholdCount = 2;
            r.ThresholdWindow = TimeSpan.FromHours(1);
            r.Conditions = [.. Environments("production", "live"), new AlertCondition("region", "eu")];
        });
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var service = scene.Service();

        var matching = await scene.AddEventsAsync(1, Now, "production");
        await TestHelper.TagEventAsync(ctx, matching.First, "region", "eu");
        await scene.AddEventsAsync(3, Now, "production");
        await service.EvaluateFrequencyAsync(scene.Issue);
        scene.Sent.Should().Be(0);

        var second = await scene.AddEventsAsync(1, Now, "live");
        await TestHelper.TagEventAsync(ctx, second.First, "region", "EU");
        await service.EvaluateFrequencyAsync(scene.Issue);
        scene.Sent.Should().Be(1);
    }

    [Fact]
    public async Task UsersAffected_CountsDifferentUsersWithinTheWindow()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.UsersAffected, r => { r.ThresholdCount = 3; r.ThresholdWindow = TimeSpan.FromHours(1); });
        var service = scene.Service();
        await scene.AddEventsAsync(3, Now.AddHours(-2), ofDifferentUsers: true);
        await scene.AddEventsAsync(5, Now);
        await scene.AddEventsAsync(2, Now, ofDifferentUsers: true);

        await service.EvaluateFrequencyAsync(scene.Issue);
        scene.Sent.Should().Be(0);

        await scene.AddEventsAsync(1, Now, ofDifferentUsers: true);
        await service.EvaluateFrequencyAsync(scene.Issue);
        scene.Sent.Should().Be(1);
    }

    [Theory]
    [InlineData(4, 7, 0, 0)] // 75% more
    [InlineData(4, 8, 0, 1)] // 100% more
    [InlineData(1, 4, 0, 0)] // too few events
    [InlineData(0, 5, 0, 1)] // from nothing
    [InlineData(4, 8, 7, 1)]
    [InlineData(4, 7, 7, 0)]
    public async Task EventIncrease_ComparesWithTheEarlierPeriod(int earlier, int recent, int daysEarlier, int alerts)
    {
        await using var scene = await ArrangeAsync(AlertTrigger.EventIncrease, r =>
        {
            r.ThresholdCount = 5;
            r.ThresholdWindow = TimeSpan.FromHours(1);
            r.ChangePercent = 100;
            r.ComparisonOffset = daysEarlier > 0 ? TimeSpan.FromDays(daysEarlier) : null;
        });
        await scene.AddEventsAsync(1, Now.AddDays(-20));
        if (earlier > 0)
            await scene.AddEventsAsync(earlier, Now.AddMinutes(-30) - (daysEarlier > 0 ? TimeSpan.FromDays(daysEarlier) : TimeSpan.FromHours(1)));
        await scene.AddEventsAsync(recent, Now.AddMinutes(-10));

        await scene.Service().EvaluateFrequencyAsync(scene.Issue);

        scene.Sent.Should().Be(alerts);
    }

    [Fact]
    public async Task EventIncrease_WithoutStoredEventsFromTheEarlierPeriod_DoesNotFire()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.EventIncrease, r => { r.ThresholdCount = 1; r.ThresholdWindow = TimeSpan.FromHours(1); r.ChangePercent = 10; });
        await scene.AddEventsAsync(3, Now);

        await scene.Service().EvaluateFrequencyAsync(scene.Issue);

        scene.Sent.Should().Be(0);
    }

    [Fact]
    public async Task EventIncrease_OfAnIssueNewerThanTheEarlierPeriod_DoesNotFire()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.EventIncrease, r => { r.ThresholdCount = 1; r.ThresholdWindow = TimeSpan.FromHours(1); r.ChangePercent = 10; });
        await scene.AddEventsAsync(1, Now.AddDays(-20));
        await scene.AddEventsAsync(3, Now);
        scene.Issue.FirstSeen = Now.AddMinutes(-90);

        await scene.Service().EvaluateFrequencyAsync(scene.Issue);

        scene.Sent.Should().Be(0);
    }

    [Fact]
    public async Task Cooldown_IsNotProlongedByTheAlertsItHoldsBack()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.NewIssue, r => r.CooldownPeriod = TimeSpan.FromMinutes(30));
        var service = scene.Service();

        foreach (var minutes in new[] { 0, 20, 40 })
        {
            scene.Time = Now.AddMinutes(minutes);
            await service.EvaluateNewIssueAsync(scene.Issue);
        }

        scene.Sent.Should().Be(2);
    }

    [Fact]
    public async Task Rule_KeepsItsConditionsAndComparison()
    {
        await using var scene = await ArrangeAsync(AlertTrigger.NewIssue);
        var projectId = scene.Issue.ProjectId;
        var created = await scene.Service().CreateRuleAsync(projectId, new CreateAlertRuleRequest("Increase", AlertTrigger.EventIncrease, scene.Rule.AlertChannelId,
            20, TimeSpan.FromHours(1), ChangePercent: 50, ComparisonOffset: TimeSpan.FromDays(7), Conditions: [new(" environment ", "production ")]));

        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var service = new AlertService(ctx, Substitute.For<IDateTime>(), [], Substitute.For<IAppConfigService>());
        var stored = (await service.GetRulesForProjectAsync(projectId)).Single(r => r.Id == created.Id);
        stored.ChangePercent.Should().Be(50);
        stored.ComparisonOffset.Should().Be(TimeSpan.FromDays(7));
        stored.Conditions.Should().Equal(new AlertCondition("environment", "production"));

        var updated = await service.UpdateRuleAsync(projectId, created.Id, new UpdateAlertRuleRequest("New", AlertTrigger.NewIssue, scene.Rule.AlertChannelId,
            null, null, null, TimeSpan.Zero, true, Conditions: [new("environment", "staging")]));
        updated!.ChangePercent.Should().BeNull();
        (await service.GetRulesForProjectAsync(projectId)).Single(r => r.Id == created.Id).Conditions.Should().Equal(new AlertCondition("environment", "staging"));
    }
}
