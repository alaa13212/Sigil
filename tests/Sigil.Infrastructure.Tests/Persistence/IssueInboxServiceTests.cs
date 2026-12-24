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

        var inbox = await Create(ctx, first.Id, second.Id).GetInboxAsync(IssueInboxView.Active, Guid.NewGuid(), Limit);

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

        var inbox = await Create(ctx, project.Id).GetInboxAsync(IssueInboxView.Active, Guid.NewGuid(), Limit);

        inbox.Items.Select(i => (i.Id, i.RecentEvents)).Should().Equal((primary.Id, 4));
    }

    [Fact]
    public async Task EveryView_SelectsItsOwnIssues()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var recent = await AddIssueAsync(ctx, project.Id, daysOld: 1);
        var mine = await AddIssueAsync(ctx, project.Id, daysOld: 30, change: i => i.AssignedToId = user.Id);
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

        (await service.GetInboxAsync(IssueInboxView.New, user.Id, Limit)).Items.Select(i => i.Id).Should().Equal(recent.Id);
        (await service.GetInboxAsync(IssueInboxView.Mine, user.Id, Limit)).Items.Select(i => i.Id).Should().Equal(mine.Id);
        (await service.GetInboxAsync(IssueInboxView.Regressed, user.Id, Limit)).Items.Select(i => i.Id).Should().Equal(regressed.Id);
    }

    [Fact]
    public async Task WithoutAVisibleProject_IsEmpty()
    {
        await using var ctx = Ctx();
        await AddIssueAsync(ctx, (await TestHelper.CreateProjectAsync(ctx)).Id, daysOld: 1, recentEvents: 3);

        var inbox = await Create(ctx).GetInboxAsync(IssueInboxView.Active, Guid.NewGuid(), Limit);

        inbox.Items.Should().BeEmpty();
        inbox.Counts.Should().BeEmpty();
    }
}
