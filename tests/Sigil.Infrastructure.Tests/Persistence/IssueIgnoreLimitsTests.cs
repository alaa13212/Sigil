using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class IssueIgnoreLimitsTests(TestDatabaseFixture fixture)
{
    // Events are received at the real time, so the clock of the tests follows it
    private readonly DateTime _start = DateTime.UtcNow.AddMinutes(-1);
    private readonly IDateTime _clock = Substitute.For<IDateTime>();
    private readonly IIssueCache _cache = Substitute.For<IIssueCache>();

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private IssueIgnoreLimits Limits(SigilDbContext ctx) => TestHelper.CreateIgnoreLimits(ctx, _clock, _cache);

    private IssueService Issues(SigilDbContext ctx) => new(ctx, Substitute.For<IEventRanker>(), _clock, _cache,
        new IssueActivityService(ctx, _clock), new EventFilterService(ctx, Substitute.For<IEventFilterCache>(), _clock, Substitute.For<IRuleEngine>()), Limits(ctx));

    private async Task<Issue> IgnoreAsync(IgnoreUntil? until, int busyHours = 0)
    {
        _clock.UtcNow.Returns(_start);
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        for (var i = 0; i < busyHours; i++)
            ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = Hour(-i), Count = 10 });
        await ctx.SaveChangesAsync();
        var user = await TestHelper.CreateUserAsync(ctx);
        await using var changed = Ctx();
        await Issues(changed).UpdateIssueStatusAsync(issue.Id, IssueStatus.Ignored, user.Id, ignoreUntil: until);
        _clock.UtcNow.Returns(DateTime.UtcNow);
        return issue;
    }

    private DateTime Hour(int offset) => new DateTime(_start.Year, _start.Month, _start.Day, _start.Hour, 0, 0, DateTimeKind.Utc).AddHours(offset);

    private async Task AddEventsAsync(Issue issue, int count, bool withUsers = false)
    {
        await using var ctx = Ctx();
        for (var i = 0; i < count; i++)
        {
            var user = withUsers ? (await TestHelper.CreateEventUserAsync(ctx, issue.ProjectId)).UniqueIdentifier : null;
            await TestHelper.CreateEventAsync(ctx, issue.ProjectId, issue.Id, userId: user);
        }
    }

    private async Task<bool> ReopensAsync(Issue issue)
    {
        await using var ctx = Ctx();
        var reopened = await Limits(ctx).ReopenReachedAsync([issue.Id]);
        await using var verify = Ctx();
        var stored = await verify.Issues.SingleAsync(i => i.Id == issue.Id);
        (stored.Status == IssueStatus.Open).Should().Be(reopened.Contains(issue.Id));
        return reopened.Contains(issue.Id);
    }

    [Fact]
    public async Task IgnoredUntilEvents_OpensWithTheLastOne_AndTellsWhy()
    {
        var issue = await IgnoreAsync(new IgnoreUntil(Events: 3));
        await AddEventsAsync(issue, 2);
        (await ReopensAsync(issue)).Should().BeFalse();

        await AddEventsAsync(issue, 1);
        (await ReopensAsync(issue)).Should().BeTrue();

        await using var ctx = Ctx();
        var stored = await ctx.Issues.Include(i => i.Activities).SingleAsync(i => i.Id == issue.Id);
        stored.IgnoredAt.Should().BeNull();
        stored.IgnoredUntilEvents.Should().BeNull();
        stored.Activities.OrderBy(a => a.Id).Select(a => (a.Action, a.Message)).Should().Equal(
            (IssueActivityAction.Ignored, "Until 3 new events."),
            (IssueActivityAction.Unresolved, "3 events arrived after it was ignored."));
        _cache.Received().InvalidateAll();
    }

    [Fact]
    public async Task EventsReceivedBeforeItWasIgnored_DoNotCount()
    {
        var issue = await IgnoreAsync(new IgnoreUntil(Events: 1));
        await AddEventsAsync(issue, 1);
        await using (var ctx = Ctx())
            await ctx.Events.Where(e => e.IssueId == issue.Id).ExecuteUpdateAsync(s => s.SetProperty(e => e.ReceivedAt, _start.AddSeconds(-1)));

        (await ReopensAsync(issue)).Should().BeFalse();
    }

    [Fact]
    public async Task IgnoredUntilUsers_CountsDifferentUsers()
    {
        var issue = await IgnoreAsync(new IgnoreUntil(Users: 2));
        await AddEventsAsync(issue, 5);
        await AddEventsAsync(issue, 1, withUsers: true);
        (await ReopensAsync(issue)).Should().BeFalse();

        await AddEventsAsync(issue, 1, withUsers: true);
        (await ReopensAsync(issue)).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 20)] // a rare issue
    [InlineData(2, 40)] // 20 events a day before
    public async Task IgnoredUntilItEscalates_DependsOnHowFrequentItWas(int busyHours, int escalation)
    {
        var issue = await IgnoreAsync(new IgnoreUntil(Escalates: true), busyHours);
        await AddEventsAsync(issue, escalation - 1);
        (await ReopensAsync(issue)).Should().BeFalse();

        await AddEventsAsync(issue, 1);
        (await ReopensAsync(issue)).Should().BeTrue();
    }

    [Fact]
    public async Task IgnoredForGood_StaysIgnored()
    {
        var issue = await IgnoreAsync(null);
        await AddEventsAsync(issue, 30, withUsers: true);

        (await ReopensAsync(issue)).Should().BeFalse();
    }

    [Fact]
    public async Task IgnoredUntilATime_OpensWhenItHasCome()
    {
        var issue = await IgnoreAsync(new IgnoreUntil(Time: _start.AddDays(1)));
        await using var ctx = Ctx();

        _clock.UtcNow.Returns(_start.AddHours(23));
        await Limits(ctx).ReopenExpiredAsync();
        (await ctx.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).Status.Should().Be(IssueStatus.Ignored);

        _clock.UtcNow.Returns(_start.AddDays(1));
        await Limits(ctx).ReopenExpiredAsync();
        (await ctx.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).Status.Should().Be(IssueStatus.Open);
    }

    [Fact]
    public async Task MergedIssues_CountAndOpenTogether()
    {
        _clock.UtcNow.Returns(_start);
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var first = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var second = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var user = await TestHelper.CreateUserAsync(ctx);
        await using (var merging = Ctx())
            await new MergeSetService(merging, new IssueActivityService(merging, _clock), _cache, _clock).CreateAsync(project.Id, [first.Id, second.Id], user.Id);
        await using (var ignoring = Ctx())
            await Issues(ignoring).BulkUpdateIssuesAsync(project.Id, new BulkIssueActionRequest([first.Id], IssueStatus.Ignored, IgnoreUntil: new IgnoreUntil(Events: 2)), user.Id);
        _clock.UtcNow.Returns(DateTime.UtcNow);

        await AddEventsAsync(first, 1);
        await AddEventsAsync(second, 1);
        (await ReopensAsync(second)).Should().BeTrue();

        await using var verify = Ctx();
        (await verify.Issues.SingleAsync(i => i.Id == first.Id)).Status.Should().Be(IssueStatus.Open);
    }

    [Fact]
    public async Task Resolving_ForgetsTheLimit_AndTheDetailsShowIt()
    {
        var issue = await IgnoreAsync(new IgnoreUntil(Users: 5));
        await using var ctx = Ctx();
        (await Issues(ctx).GetIssueDetailAsync(issue.Id))!.IgnoredUntil.Should().Be(new IgnoreUntil(Users: 5));

        await Issues(ctx).UpdateIssueStatusAsync(issue.Id, IssueStatus.Resolved);

        await using var verify = Ctx();
        (await Issues(verify).GetIssueDetailAsync(issue.Id))!.IgnoredUntil.Should().BeNull();
        (await verify.Issues.SingleAsync(i => i.Id == issue.Id)).IgnoredAt.Should().BeNull();
    }

    [Fact]
    public async Task IgnoringUntilLater_AcceptsRejectedEventsAgain()
    {
        var issue = await IgnoreAsync(null);
        await using var ctx = Ctx();
        await Issues(ctx).UpdateIssueStatusAsync(issue.Id, IssueStatus.Ignored, ignoreFutureEvents: true);
        await using var changed = Ctx();
        await Issues(changed).UpdateIssueStatusAsync(issue.Id, IssueStatus.Ignored, ignoreUntil: new IgnoreUntil(Events: 5));

        await using var verify = Ctx();
        (await verify.Issues.SingleAsync(i => i.Id == issue.Id)).IgnoreFilterId.Should().BeNull();
        (await verify.EventFilters.AnyAsync(f => f.Value == issue.Fingerprint)).Should().BeFalse();
    }

    [Theory]
    [InlineData(IssueStatus.Resolved, false)]
    [InlineData(IssueStatus.Ignored, true)]
    public async Task ALimit_NeedsAnIgnoredIssueThatStillReceivesEvents(IssueStatus status, bool reject)
    {
        _clock.UtcNow.Returns(_start);
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        var act = () => Issues(ctx).UpdateIssueStatusAsync(issue.Id, status, ignoreFutureEvents: reject, ignoreUntil: new IgnoreUntil(Events: 5));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
