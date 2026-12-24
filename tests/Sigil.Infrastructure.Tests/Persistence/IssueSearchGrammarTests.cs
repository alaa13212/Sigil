using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Search;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class IssueSearchGrammarTests(TestDatabaseFixture fixture)
{
    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static IssueService Create(SigilDbContext ctx) => new(
        ctx,
        Substitute.For<IEventRanker>(),
        Substitute.For<IDateTime>(),
        Substitute.For<IIssueCache>(),
        Substitute.For<IIssueActivityLogger>(),
        Substitute.For<IEventFilterService>());

    private static string UniqueRelease() => $"app@{Guid.NewGuid():N}";

    private static async Task TagIssueAsync(SigilDbContext ctx, int issueId, string key, string value)
    {
        var tagKey = await ctx.TagKeys.FirstOrDefaultAsync(t => t.Key == key) ??
                     await TestHelper.CreateTagKeyAsync(ctx, key);
        var tagValue = await ctx.TagValues.FirstOrDefaultAsync(v => v.TagKeyId == tagKey.Id && v.Value == value);
        if (tagValue is null)
        {
            tagValue = new TagValue { TagKeyId = tagKey.Id, Value = value };
            ctx.TagValues.Add(tagValue);
            await ctx.SaveChangesAsync();
        }

        ctx.IssueTags.Add(new IssueTag { IssueId = issueId, TagValueId = tagValue.Id });
        await ctx.SaveChangesAsync();
    }

    private static async Task<DateTime> SetLastChangedAsync(SigilDbContext ctx, int issueId, DateTime value)
    {
        var issue = await ctx.Issues.FindAsync(issueId);
        issue!.LastChangedAt = value;
        await ctx.SaveChangesAsync();
        return value;
    }

    // ── Titles ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_TitleWithPlaceholders_ShowsAndFindsTheMessageOfTheExampleEvent()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id, "Order {int} was rejected");
        issue.SuggestedEventMessage = "Order 812 was rejected";
        await TestHelper.CreateIssueAsync(ctx, project.Id, "Something else");
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams { Search = "Order 812" });

        result.Items.Should().ContainSingle().Which.Title.Should().Be("Order 812 was rejected");
    }

    // ── Context ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_IssueWithoutCulprit_TellsTheCircumstancesOfItsExampleEvent()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());
        var plain = await TestHelper.CreateIssueAsync(ctx, project.Id, "Sync finished late");
        var placed = await TestHelper.CreateIssueAsync(ctx, project.Id, "Payment failed");
        placed.Culprit = "Shop.Orders in Pay";
        foreach (var issue in new[] { plain, placed })
        {
            var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, logger: "Shop.Sync", releaseId: release.Id);
            await TestHelper.TagEventAsync(ctx, evt.Id, "transaction", "NightlySync");
            await TestHelper.TagEventAsync(ctx, evt.Id, "environment", "staging");
            issue.SuggestedEventId = evt.Id;
        }
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams());

        result.Items.Single(i => i.Id == plain.Id).Context
            .Should().Be(new IssueContext("NightlySync", "Shop.Sync", release.RawName, "staging"));
        result.Items.Single(i => i.Id == placed.Id).Context.Should().BeNull();
    }

    // ── release: ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_ReleaseToken_OnlyReturnsIssuesSeenInThatRelease()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var releaseName = UniqueRelease();
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, releaseName);
        var otherRelease = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());

        var inRelease = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var inOtherRelease = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var neverSeen = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, inRelease.Id, releaseId: release.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, inOtherRelease.Id, releaseId: otherRelease.Id);

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = $"release:{releaseName}" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([inRelease.Id]);
    }

    [Fact]
    public async Task GetSummaries_ReleaseTokenWithAnUnknownName_ReturnsNothing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = $"release:{UniqueRelease()}" });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
        result.Items.Should().NotContain(i => i.Id == issue.Id);
    }

    [Fact]
    public async Task GetSummaries_SeveralReleaseTokens_RequireEveryRelease()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var first = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());
        var second = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());

        var both = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var onlyFirst = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, both.Id, releaseId: first.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, both.Id, releaseId: second.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, onlyFirst.Id, releaseId: first.Id);

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = $"release:{first.RawName} release:{second.RawName}" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([both.Id]);
    }

    [Fact]
    public async Task GetSummaries_ReleaseToken_AppliesTogetherWithATagFilter()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());
        var env = UniqueRelease();

        var matching = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var wrongTag = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var wrongRelease = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, matching.Id, releaseId: release.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, wrongTag.Id, releaseId: release.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, wrongRelease.Id);
        await TagIssueAsync(ctx, matching.Id, "env", env);
        await TagIssueAsync(ctx, wrongRelease.Id, "env", env);
        await TagIssueAsync(ctx, wrongTag.Id, "env", "other");

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = $"env:{env} release:{release.RawName}" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([matching.Id]);
    }

    // ── is:assigned / is:unassigned ──────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_AssignedToken_OnlyReturnsAssignedIssues()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var assigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var unassigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        assigned.AssignedToId = user.Id;
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "is:assigned" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([assigned.Id]);
        result.Items.Should().NotContain(i => i.Id == unassigned.Id);
    }

    [Fact]
    public async Task GetSummaries_UnassignedToken_OnlyReturnsIssuesWithoutAnAssignee()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var assigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var unassigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        assigned.AssignedToId = user.Id;
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "is:unassigned" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([unassigned.Id]);
        result.Items.Should().NotContain(i => i.Id == assigned.Id);
    }

    [Fact]
    public async Task GetSummaries_MineToken_OnlyReturnsIssuesOfTheViewer()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var viewer = await TestHelper.CreateUserAsync(ctx);
        var colleague = await TestHelper.CreateUserAsync(ctx);
        var mine = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var theirs = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateIssueAsync(ctx, project.Id);
        mine.AssignedToId = viewer.Id;
        theirs.AssignedToId = colleague.Id;
        await ctx.SaveChangesAsync();

        var service = Create(ctx);
        var result = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams { Search = "is:mine", ViewerUserId = viewer.Id });
        var anonymous = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams { Search = "is:mine" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([mine.Id]);
        anonymous.Items.Should().BeEmpty();
    }

    // ── Status counts ────────────────────────────────────────────────────────

    [Fact]
    public async Task GetStatusCounts_IgnoresTheStatusFilterButAppliesTheOthers()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        IssueStatus[] statuses = [IssueStatus.Open, IssueStatus.Open, IssueStatus.Resolved];
        foreach (var status in statuses)
        {
            var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
            issue.Status = status;
        }
        var assigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        assigned.Status = IssueStatus.Ignored;
        assigned.AssignedToId = user.Id;
        await ctx.SaveChangesAsync();

        var counts = await Create(ctx).GetStatusCountsAsync(project.Id,
            new IssueQueryParams { Status = IssueStatus.Open, Search = "is:unassigned" });

        counts.For(IssueStatus.Open).Should().Be(2);
        counts.For(IssueStatus.Resolved).Should().Be(1);
        counts.For(IssueStatus.Ignored).Should().Be(0);
        counts.For(null).Should().Be(3);
    }

    // ── Changes ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetChanges_CountsMatchingIssuesWithEventsOrChangesAfterTheInstant()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var loadedAt = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        async Task AddAsync(DateTime lastSeen, DateTime lastChanged, IssueStatus status = IssueStatus.Open)
        {
            var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
            issue.LastSeen = lastSeen;
            issue.LastChangedAt = lastChanged;
            issue.Status = status;
            await ctx.SaveChangesAsync();
        }
        await AddAsync(loadedAt, loadedAt);
        await AddAsync(loadedAt.AddMinutes(1), loadedAt);
        await AddAsync(loadedAt, loadedAt.AddMinutes(2));
        await AddAsync(loadedAt.AddMinutes(3), loadedAt, IssueStatus.Ignored);
        var query = new IssueQueryParams { Status = IssueStatus.Open };

        var first = await Create(ctx).GetChangesAsync(project.Id, query, since: null);
        var later = await Create(ctx).GetChangesAsync(project.Id, query, loadedAt);

        first.Updated.Should().Be(0);
        first.Latest.Should().Be(loadedAt.AddMinutes(2));
        later.Updated.Should().Be(2);
    }

    [Fact]
    public async Task GetChanges_WithoutAnyIssue_HasNoLatestInstant()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        var changes = await Create(ctx).GetChangesAsync(project.Id, new IssueQueryParams(), since: null);

        changes.Latest.Should().BeNull();
    }

    // ── Tag suggestions ──────────────────────────────────────────────────────

    [Fact]
    public async Task SuggestTags_CompletesKeysAndValuesOfTheProjectOnly()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var other = await TestHelper.CreateProjectAsync(ctx);
        var first = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var second = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var foreign = await TestHelper.CreateIssueAsync(ctx, other.Id);
        await TagIssueAsync(ctx, first.Id, "zone", "eu_west");
        await TagIssueAsync(ctx, second.Id, "zone", "eu_west");
        await TagIssueAsync(ctx, second.Id, "zone", "us");
        await TagIssueAsync(ctx, foreign.Id, "zone", "asia");
        await TagIssueAsync(ctx, first.Id, "tier", "gold");
        var search = new SearchService(ctx, new EveryProjectAccessService(ctx));

        (await search.SuggestTagsAsync(project.Id, null, "ZO")).Should().Equal(new TagSuggestion("zone", 2));
        (await search.SuggestTagsAsync(project.Id, "zone", "")).Should().Equal(new TagSuggestion("eu_west", 2), new TagSuggestion("us", 1));
        (await search.SuggestTagsAsync(project.Id, "zone", "u_w")).Should().Equal(new TagSuggestion("eu_west", 2));
        (await search.SuggestTagsAsync(project.Id, "zone", "%")).Should().BeEmpty();
    }

    // ── Affected users ───────────────────────────────────────────────────────

    [Fact]
    public async Task GetAffectedUserCounts_CountsEachUserOnceAndCoversTheWholeMergeSet()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var first = await TestHelper.CreateEventUserAsync(ctx, project.Id);
        var second = await TestHelper.CreateEventUserAsync(ctx, project.Id);
        var primary = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var member = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var withoutUsers = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, primary.Id, userId: first.UniqueIdentifier);
        await TestHelper.CreateEventAsync(ctx, project.Id, primary.Id, userId: first.UniqueIdentifier);
        await TestHelper.CreateEventAsync(ctx, project.Id, member.Id, userId: first.UniqueIdentifier);
        await TestHelper.CreateEventAsync(ctx, project.Id, member.Id, userId: second.UniqueIdentifier);
        await TestHelper.CreateEventAsync(ctx, project.Id, withoutUsers.Id);

        var service = Create(ctx);
        List<int> ids = [primary.Id, member.Id, withoutUsers.Id];
        var separate = await service.GetAffectedUserCountsAsync(project.Id, ids);

        var set = new MergeSet { ProjectId = project.Id, PrimaryIssueId = primary.Id, CreatedAt = DateTime.UtcNow };
        ctx.MergeSets.Add(set);
        await ctx.SaveChangesAsync();
        await ctx.Issues.Where(i => i.Id == primary.Id || i.Id == member.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.MergeSetId, set.Id));
        var merged = await service.GetAffectedUserCountsAsync(project.Id, ids);

        separate.Should().BeEquivalentTo(new Dictionary<int, int> { [primary.Id] = 1, [member.Id] = 2 });
        merged[primary.Id].Should().Be(2);
    }

    [Fact]
    public async Task GetAffectedUserCounts_LeavesOutIssuesOfAnotherProject()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var other = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateEventUserAsync(ctx, other.Id);
        var foreign = await TestHelper.CreateIssueAsync(ctx, other.Id);
        await TestHelper.CreateEventAsync(ctx, other.Id, foreign.Id, userId: user.UniqueIdentifier);

        (await Create(ctx).GetAffectedUserCountsAsync(project.Id, [foreign.Id])).Should().BeEmpty();
    }

    [Fact]
    public async Task GetSummaries_AssignmentToken_AppliesTogetherWithAReleaseToken()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());
        var unassigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var assigned = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, unassigned.Id, releaseId: release.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, assigned.Id, releaseId: release.Id);
        assigned.AssignedToId = user.Id;
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = $"is:unassigned release:{release.RawName}" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([unassigned.Id]);
    }

    // ── is:bookmarked ────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_BookmarkedToken_OnlyReturnsTheViewersBookmarks()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var viewer = await TestHelper.CreateUserAsync(ctx);
        var other = await TestHelper.CreateUserAsync(ctx);
        var mine = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var notMine = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var theirs = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.UserIssueStates.Add(new UserIssueState { UserId = viewer.Id, IssueId = mine.Id, IsBookmarked = true });
        ctx.UserIssueStates.Add(new UserIssueState { UserId = other.Id, IssueId = theirs.Id, IsBookmarked = true });
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams
        {
            Search = "is:bookmarked",
            BookmarkedByUserId = viewer.Id
        });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([mine.Id]);
        result.Items.Should().NotContain(i => i.Id == notMine.Id || i.Id == theirs.Id);
    }

    [Fact]
    public async Task GetSummaries_BookmarkedTokenWithoutAViewer_ReturnsNothing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var viewer = await TestHelper.CreateUserAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.UserIssueStates.Add(new UserIssueState { UserId = viewer.Id, IssueId = issue.Id, IsBookmarked = true });
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "is:bookmarked" });

        result.Items.Should().BeEmpty();
    }

    // ── is:unviewed ──────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_UnviewedToken_ExcludesIssuesTheViewerHasSeenSinceTheyChanged()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var viewer = await TestHelper.CreateUserAsync(ctx);
        var changed = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

        var neverViewed = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var viewedBeforeChange = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var viewedAfterChange = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await SetLastChangedAsync(ctx, neverViewed.Id, changed);
        await SetLastChangedAsync(ctx, viewedBeforeChange.Id, changed);
        await SetLastChangedAsync(ctx, viewedAfterChange.Id, changed);
        ctx.UserIssueStates.Add(new UserIssueState
        {
            UserId = viewer.Id, IssueId = viewedBeforeChange.Id, LastViewedAt = changed.AddDays(-1)
        });
        ctx.UserIssueStates.Add(new UserIssueState
        {
            UserId = viewer.Id, IssueId = viewedAfterChange.Id, LastViewedAt = changed.AddDays(1)
        });
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams
        {
            Search = "is:unviewed",
            ViewerUserId = viewer.Id
        });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([neverViewed.Id, viewedBeforeChange.Id]);
        result.Items.Should().NotContain(i => i.Id == viewedAfterChange.Id);
    }

    [Fact]
    public async Task GetSummaries_UnviewedToken_MatchesTheUnviewedFlagOnTheSummary()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var viewer = await TestHelper.CreateUserAsync(ctx);
        var changed = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var unviewed = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var viewed = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await SetLastChangedAsync(ctx, unviewed.Id, changed);
        await SetLastChangedAsync(ctx, viewed.Id, changed);
        ctx.UserIssueStates.Add(new UserIssueState
        {
            UserId = viewer.Id, IssueId = viewed.Id, LastViewedAt = changed.AddDays(1)
        });
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams
        {
            Search = "is:unviewed",
            ViewerUserId = viewer.Id
        });

        result.Items.Should().ContainSingle().Which.IsUnviewed.Should().BeTrue();
    }

    [Fact]
    public async Task GetSummaries_UnviewedTokenWithoutAViewer_ReturnsNothing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        await TestHelper.CreateIssueAsync(ctx, project.Id);

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "is:unviewed" });

        result.Items.Should().BeEmpty();
    }

    // ── tag filter combination ───────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_SeveralTagFilters_RequireEveryOneOfThem()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var both = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var onlyFirst = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var onlySecond = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TagIssueAsync(ctx, both.Id, "env", "prod");
        await TagIssueAsync(ctx, both.Id, "region", "eu");
        await TagIssueAsync(ctx, onlyFirst.Id, "env", "prod");
        await TagIssueAsync(ctx, onlySecond.Id, "region", "eu");

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "env:prod region:eu" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([both.Id]);
    }

    [Fact]
    public async Task GetSummaries_RepeatedTagFilter_StillMatchesTheIssuesThatHaveIt()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var tagged = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var untagged = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TagIssueAsync(ctx, tagged.Id, "env", "prod");

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "env:prod env:prod" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([tagged.Id]);
        result.Items.Should().NotContain(i => i.Id == untagged.Id);
    }

    // ── free text ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("timeout")]
    [InlineData("Gateway timeout")]
    [InlineData("System.Timeout")]
    [InlineData("'(currency'")]
    [InlineData("\\")]
    public async Task GetSummaries_FreeText_MatchesPartsOfNamesAndSpecialCharacters(string search)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var match = await TestHelper.CreateIssueAsync(ctx, project.Id, "No rate for '(currency' in C:\\rates");
        match.ExceptionType = "System.TimeoutException";
        match.Culprit = "Shop.StripeGateway in ChargeAsync";
        await TestHelper.CreateIssueAsync(ctx, project.Id, "Something else");
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams { Search = search });

        result.Items.Select(i => i.Id).Should().Equal(match.Id);
    }

    [Theory]
    [InlineData("a(b")]
    [InlineData("&")]
    [InlineData("!| <->")]
    public async Task GetSummaries_FreeTextThatIsNoValidTextQuery_ReturnsNothing(string search)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        await TestHelper.CreateIssueAsync(ctx, project.Id);

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams { Search = search });

        result.Items.Should().BeEmpty();
    }

    // ── regression guards ────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_NoSearch_FiltersNothing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var first = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var second = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, UniqueRelease());
        await TestHelper.CreateEventAsync(ctx, project.Id, first.Id, releaseId: release.Id);

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams());

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([first.Id, second.Id]);
        result.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GetSummaries_FreeTextOnly_IsUnaffectedByTheReservedTokens()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id, "Test Issue");
        await TagIssueAsync(ctx, issue.Id, "env", "prod");

        var result = await Create(ctx).GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Search = "env:prod" });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([issue.Id]);
    }
}
