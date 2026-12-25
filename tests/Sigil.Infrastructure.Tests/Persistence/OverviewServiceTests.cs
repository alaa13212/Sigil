using Sigil.Application.Interfaces;
using Sigil.Application.Models.Overview;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class OverviewServiceTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Now = new(2026, 5, 20, 12, 0, 0, DateTimeKind.Utc);

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static OverviewService Create(SigilDbContext ctx, params int[] visibleProjects)
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(Now);
        return new OverviewService(ctx, new StubProjectAccessService(visibleProjects), clock);
    }

    private static async Task<Team> AddTeamAsync(SigilDbContext ctx, params Project[] projects)
    {
        var team = new Team { Name = $"Team-{Guid.NewGuid():N}" };
        ctx.Teams.Add(team);
        await ctx.SaveChangesAsync();
        foreach (var project in projects)
            project.TeamId = team.Id;
        await ctx.SaveChangesAsync();
        return team;
    }

    private static async Task<Issue> AddIssueAsync(SigilDbContext ctx, int projectId, int daysOld, IssueStatus status = IssueStatus.Open)
    {
        var issue = await TestHelper.CreateIssueAsync(ctx, projectId);
        issue.FirstSeen = issue.LastSeen = Now.AddDays(-daysOld);
        issue.Status = status;
        await ctx.SaveChangesAsync();
        return issue;
    }

    [Fact]
    public async Task IngestionProblems_CountFailuresAndTheLossesOfTheLastDay()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var other = await TestHelper.CreateProjectAsync(ctx);
        ctx.RawEnvelopes.AddRange(
            new RawEnvelope { ProjectId = project.Id, RawData = "{}", ReceivedAt = Now, Error = "Broken" },
            new RawEnvelope { ProjectId = project.Id, RawData = "{}", ReceivedAt = Now });
        ctx.IngestionLosses.AddRange(
            new IngestionLoss { ProjectId = project.Id, Hour = Now.AddHours(-1), Reason = IngestionLossReason.RateLimited, Count = 5 },
            new IngestionLoss { ProjectId = project.Id, Hour = Now.AddHours(-2), Reason = IngestionLossReason.RateLimited, Count = 2 },
            new IngestionLoss { ProjectId = project.Id, Hour = Now.AddDays(-2), Reason = IngestionLossReason.RateLimited, Count = 100 },
            new IngestionLoss { ProjectId = project.Id, Hour = Now, Reason = IngestionLossReason.QueueFull, Count = 3 },
            new IngestionLoss { ProjectId = project.Id, Hour = Now, Reason = IngestionLossReason.NotStorable, Count = 1 },
            new IngestionLoss { ProjectId = other.Id, Hour = Now, Reason = IngestionLossReason.QueueFull, Count = 50 });
        await ctx.SaveChangesAsync();

        (await Create(ctx).GetIngestionProblemsAsync(project.Id)).Should().Be(new IngestionProblems(Failed: 1, RateLimited: 7, Dropped: 4, new SdkLosses(0, 0, 0, 0)));
    }

    [Fact]
    public async Task TeamProjects_AreTheVisibleOnesOfTheTeam_WorstFirst()
    {
        await using var ctx = Ctx();
        var calm = await TestHelper.CreateProjectAsync(ctx);
        var troubled = await TestHelper.CreateProjectAsync(ctx);
        var hidden = await TestHelper.CreateProjectAsync(ctx);
        var elsewhere = await TestHelper.CreateProjectAsync(ctx);
        var team = await AddTeamAsync(ctx, calm, troubled, hidden);
        await AddIssueAsync(ctx, calm.Id, daysOld: 30);
        await AddIssueAsync(ctx, troubled.Id, daysOld: 1);
        await AddIssueAsync(ctx, troubled.Id, daysOld: 30);
        await AddIssueAsync(ctx, troubled.Id, daysOld: 1, IssueStatus.Resolved);

        var projects = await Create(ctx, calm.Id, troubled.Id, elsewhere.Id).GetTeamProjectsAsync(team.Id);

        projects.Select(p => (p.Id, p.OpenIssues, p.NewIssues)).Should().Equal((troubled.Id, 2, 1), (calm.Id, 1, 0));
    }

    [Fact]
    public async Task TeamProjects_ShowTheHealthOfTheLatestRelease()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var team = await AddTeamAsync(ctx, project);
        var old = await TestHelper.CreateReleaseAsync(ctx, project.Id, "1.0", firstSeen: Now.AddDays(-20));
        var latest = await TestHelper.CreateReleaseAsync(ctx, project.Id, "2.0", firstSeen: Now.AddDays(-3));
        var known = await AddIssueAsync(ctx, project.Id, daysOld: 15);
        var introduced = await AddIssueAsync(ctx, project.Id, daysOld: 2);
        foreach (var (issue, release, daysAgo) in new[] { (known, old, 15), (known, latest, 1), (introduced, latest, 2), (introduced, latest, 1) })
        {
            var e = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: Now.AddDays(-daysAgo));
            e.ReleaseId = release.Id;
        }
        await ctx.SaveChangesAsync();

        var overview = (await Create(ctx, project.Id).GetTeamProjectsAsync(team.Id)).Single();

        overview.LatestRelease.Should().Be(new LatestRelease(latest.Id, "2.0", latest.FirstSeenAt, NewIssues: 1, AffectedIssues: 2));
        overview.Events.Should().Be(3);
        overview.LastEventAt.Should().Be(Now.AddDays(-1));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TeamProjects_NoticeAProjectThatStoppedReporting(bool reportsToday, bool quiet)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var team = await AddTeamAsync(ctx, project);
        var issue = await AddIssueAsync(ctx, project.Id, daysOld: 30);
        for (var day = 2; day <= 7; day++)
            ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = Now.AddDays(-day), Count = 10 });
        if (reportsToday)
            ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = Now.AddHours(-3), Count = 1 });
        await ctx.SaveChangesAsync();

        var overview = (await Create(ctx, project.Id).GetTeamProjectsAsync(team.Id)).Single();

        overview.Quiet.Should().Be(quiet ? new QuietProject(60) : null);
    }

    [Fact]
    public async Task TeamProjects_AreNotQuiet_WhileSessionsArrive()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var team = await AddTeamAsync(ctx, project);
        var issue = await AddIssueAsync(ctx, project.Id, daysOld: 30);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, "app@1");
        ctx.EventBuckets.AddRange(Enumerable.Range(2, 6).Select(day => new EventBucket { IssueId = issue.Id, BucketStart = Now.AddDays(-day), Count = 10 }));
        ctx.ReleaseSessions.Add(new ReleaseSessions { ReleaseId = release.Id, Environment = "", Hour = Now.AddHours(-1), Started = 10, Crashed = 1 });
        await ctx.SaveChangesAsync();

        var overview = (await Create(ctx, project.Id).GetTeamProjectsAsync(team.Id)).Single();

        overview.Quiet.Should().BeNull();
        overview.LatestRelease!.Health!.CrashFreeSessions.Should().Be(0.9m);
    }
}
