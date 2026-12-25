using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class IssueInboxServiceTests(TestDatabaseFixture fixture)
{
    private const int Limit = 10;
    private static readonly DateTime Now = new(2026, 5, 20, 12, 0, 0, DateTimeKind.Utc);

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static IssueInboxService Create(SigilDbContext ctx, params int[] visibleProjects)
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(Now);
        return new IssueInboxService(ctx, new StubProjectAccessService(visibleProjects), clock);
    }

    private static async Task<Issue> AddIssueAsync(SigilDbContext ctx, int projectId, int daysOld, int recentEvents = 0, Action<Issue>? change = null)
    {
        var issue = await TestHelper.CreateIssueAsync(ctx, projectId);
        issue.FirstSeen = issue.LastSeen = Now.AddDays(-daysOld);
        change?.Invoke(issue);
        if (recentEvents > 0)
            ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = Now.AddHours(-2), Count = recentEvents });
        await ctx.SaveChangesAsync();
        return issue;
    }

    [Fact]
    public async Task Active_RanksOpenIssuesOfEveryVisibleProjectByRecentEvents()
    {
        await using var ctx = Ctx();
        var first = await TestHelper.CreateProjectAsync(ctx);
        var second = await TestHelper.CreateProjectAsync(ctx);
        var hidden = await TestHelper.CreateProjectAsync(ctx);
        var quiet = await AddIssueAsync(ctx, first.Id, daysOld: 30, recentEvents: 2);
        var busy = await AddIssueAsync(ctx, second.Id, daysOld: 30, recentEvents: 9);
        await AddIssueAsync(ctx, first.Id, daysOld: 30);
        await AddIssueAsync(ctx, first.Id, daysOld: 30, recentEvents: 50, i => i.Status = IssueStatus.Resolved);
        await AddIssueAsync(ctx, hidden.Id, daysOld: 30, recentEvents: 99);

        var inbox = await Create(ctx, first.Id, second.Id).GetInboxAsync(new IssueInboxQuery(IssueInboxView.Active, Limit));

        inbox.Items.Select(i => (i.Id, i.RecentEvents)).Should().Equal((busy.Id, 9), (quiet.Id, 2));
        inbox.Items[0].ProjectName.Should().Be(second.Name);
        inbox.Counts[IssueInboxView.Active].Should().Be(2);
    }

    [Fact]
    public async Task Active_AddsUpTheEventsOfAMergeSetOnItsPrimaryIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var primary = await AddIssueAsync(ctx, project.Id, daysOld: 30);
        var member = await AddIssueAsync(ctx, project.Id, daysOld: 30, recentEvents: 4);
        var set = new MergeSet { ProjectId = project.Id, PrimaryIssueId = primary.Id, CreatedAt = Now };
        ctx.MergeSets.Add(set);
        await ctx.SaveChangesAsync();
        await ctx.Issues.Where(i => i.Id == primary.Id || i.Id == member.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.MergeSetId, set.Id));

        var inbox = await Create(ctx, project.Id).GetInboxAsync(new IssueInboxQuery(IssueInboxView.Active, Limit));

        inbox.Items.Select(i => (i.Id, i.RecentEvents)).Should().Equal((primary.Id, 4));
    }

    [Fact]
    public async Task EveryView_SelectsItsOwnIssues()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var recent = await AddIssueAsync(ctx, project.Id, daysOld: 1);
        var regressed = await AddIssueAsync(ctx, project.Id, daysOld: 30);
        var tagKey = await ctx.TagKeys.FirstOrDefaultAsync(k => k.Key == SystemTags.Regression)
                     ?? await TestHelper.CreateTagKeyAsync(ctx, SystemTags.Regression);
        var tagValue = await ctx.TagValues.FirstOrDefaultAsync(v => v.TagKeyId == tagKey.Id && v.Value == "true");
        if (tagValue is null)
        {
            tagValue = new TagValue { TagKeyId = tagKey.Id, Value = "true" };
            ctx.TagValues.Add(tagValue);
            await ctx.SaveChangesAsync();
        }
        ctx.IssueTags.Add(new IssueTag { IssueId = regressed.Id, TagValueId = tagValue.Id });
        await ctx.SaveChangesAsync();
        var service = Create(ctx, project.Id);

        (await service.GetInboxAsync(new IssueInboxQuery(IssueInboxView.New, Limit))).Items.Select(i => i.Id).Should().Equal(recent.Id);
        (await service.GetInboxAsync(new IssueInboxQuery(IssueInboxView.Regressed, Limit))).Items.Select(i => i.Id).Should().Equal(regressed.Id);
    }

    [Fact]
    public async Task Important_RanksBySeverityAndAffectedUsers_AndCountsTheUsers()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var noisy = await AddIssueAsync(ctx, project.Id, daysOld: 30, recentEvents: 500, i => i.Level = Severity.Info);
        var oneUser = await AddIssueAsync(ctx, project.Id, daysOld: 30, recentEvents: 3, i => i.Level = Severity.Error);
        var manyUsers = await AddIssueAsync(ctx, project.Id, daysOld: 30, recentEvents: 3, i => i.Level = Severity.Error);
        await AddIssueAsync(ctx, project.Id, daysOld: 30, change: i => i.Level = Severity.Fatal);
        var users = new List<string>();
        for (var i = 0; i < 3; i++)
            users.Add((await TestHelper.CreateEventUserAsync(ctx, project.Id)).UniqueIdentifier);
        foreach (var user in users)
        {
            await TestHelper.CreateEventAsync(ctx, project.Id, manyUsers.Id, timestamp: Now.AddHours(-2), userId: user);
            await TestHelper.CreateEventAsync(ctx, project.Id, oneUser.Id, timestamp: Now.AddHours(-2), userId: users[0]);
        }

        var inbox = await Create(ctx, project.Id).GetInboxAsync(new IssueInboxQuery(IssueInboxView.Important, Limit));

        inbox.Items.Select(i => (i.Id, i.AffectedUsers)).Should().Equal((manyUsers.Id, 3), (oneUser.Id, 1), (noisy.Id, 0));
        inbox.Counts[IssueInboxView.Important].Should().Be(3);
    }

    [Fact]
    public async Task ProjectAndTeam_NarrowTheVisibleProjects()
    {
        await using var ctx = Ctx();
        var inTeam = await TestHelper.CreateProjectAsync(ctx);
        var hidden = await TestHelper.CreateProjectAsync(ctx);
        var elsewhere = await TestHelper.CreateProjectAsync(ctx);
        var team = new Team { Name = $"Team-{Guid.NewGuid():N}" };
        ctx.Teams.Add(team);
        await ctx.SaveChangesAsync();
        inTeam.TeamId = hidden.TeamId = team.Id;
        var expected = await AddIssueAsync(ctx, inTeam.Id, daysOld: 1);
        await AddIssueAsync(ctx, hidden.Id, daysOld: 1);
        await AddIssueAsync(ctx, elsewhere.Id, daysOld: 1);
        var service = Create(ctx, inTeam.Id, elsewhere.Id);

        async Task<IEnumerable<int>> IdsAsync(int? project = null, int? teamId = null) =>
            (await service.GetInboxAsync(new IssueInboxQuery(IssueInboxView.New, Limit, project, teamId))).Items.Select(i => i.Id);

        (await IdsAsync(teamId: team.Id)).Should().Equal(expected.Id);
        (await IdsAsync(project: inTeam.Id)).Should().Equal(expected.Id);
        (await IdsAsync(project: hidden.Id)).Should().BeEmpty();
        (await IdsAsync(project: elsewhere.Id, teamId: team.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutAVisibleProject_IsEmpty()
    {
        await using var ctx = Ctx();
        await AddIssueAsync(ctx, (await TestHelper.CreateProjectAsync(ctx)).Id, daysOld: 1, recentEvents: 3);

        var inbox = await Create(ctx).GetInboxAsync(new IssueInboxQuery(IssueInboxView.Active, Limit));

        inbox.Items.Should().BeEmpty();
        inbox.Counts.Should().BeEmpty();
    }

    [Fact]
    public async Task Drops_CompareTheLatestReleaseWithTheOneBefore_InTheSameEnvironmentAndPackage()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var hidden = await TestHelper.CreateProjectAsync(ctx);

        await AddAsync(project, "app@1", null, daysOld: 9, ("production", 1000, 5), ("staging", 1000, 200));
        await AddAsync(project, "app@2", null, daysOld: 5, ("production", 1000, 50), ("staging", 1000, 200));
        await AddAsync(project, "app@3", null, daysOld: 1, ("production", 20, 20)); // too few sessions to tell
        await AddAsync(project, "tool@1", "tool", daysOld: 1, ("production", 1000, 500)); // has nothing before it
        await AddAsync(hidden, "app@1", null, daysOld: 9, ("production", 1000, 0));
        await AddAsync(hidden, "app@2", null, daysOld: 5, ("production", 1000, 500));

        var inbox = await Create(ctx, project.Id).GetInboxAsync(new IssueInboxQuery(IssueInboxView.Important, Limit));

        inbox.Drops.Should().ContainSingle().Which.Should().Match<Sigil.Application.Models.Releases.CrashFreeDrop>(d =>
            d.Release == "app@2" && d.Environment == "production" && d.CrashFree == 0.95m && d.PreviousRelease == "app@1" && d.PreviousCrashFree == 0.995m);

        async Task AddAsync(Project owner, string name, string? package, int daysOld, params (string Environment, int Started, int Crashed)[] sessions)
        {
            var release = await TestHelper.CreateReleaseAsync(ctx, owner.Id, name, firstSeen: Now.AddDays(-daysOld));
            release.Package = package;
            ctx.ReleaseSessions.AddRange(sessions.Select(s => new ReleaseSessions
                { ReleaseId = release.Id, Environment = s.Environment, Hour = Now.AddHours(-1), Started = s.Started, Crashed = s.Crashed }));
            await ctx.SaveChangesAsync();
        }
    }
}
