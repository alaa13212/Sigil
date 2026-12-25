using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class IssueServiceTests(TestDatabaseFixture fixture)
{
    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static IIssueCache MissCache()
    {
        var cache = Substitute.For<IIssueCache>();
        cache.TryGet(Arg.Any<int>(), Arg.Any<string>(), out Arg.Any<Issue?>()).Returns(false);
        return cache;
    }

    private static IDateTime StubDateTime(DateTime? utcNow = null)
    {
        var dt = Substitute.For<IDateTime>();
        dt.UtcNow.Returns(utcNow ?? new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc));
        return dt;
    }

    private static IEventRanker StubRanker()
    {
        var ranker = Substitute.For<IEventRanker>();
        ranker.GetMostRelevantEvent(Arg.Any<IEnumerable<ParsedEvent>>())
            .Returns(ci => ci.Arg<IEnumerable<ParsedEvent>>().First());
        return ranker;
    }

    private static IIssueActivityLogger StubActivityLogger()
    {
        var logger = Substitute.For<IIssueActivityLogger>();
        logger.LogActivityAsync(Arg.Any<int>(), Arg.Any<IssueActivityAction>(), Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<Dictionary<string, string>?>())
            .Returns(new IssueActivity { Action = IssueActivityAction.Created, Timestamp = DateTime.UtcNow });
        return logger;
    }

    private static IEventFilterService StubFilterService()
        => Substitute.For<IEventFilterService>();

    private IssueService Create(SigilDbContext ctx,
        IIssueCache? cache = null,
        IDateTime? dateTime = null,
        IIssueActivityLogger? activityLogger = null,
        IEventFilterService? filterService = null)
        => new(ctx, StubRanker(), dateTime ?? StubDateTime(), cache ?? MissCache(),
               activityLogger ?? StubActivityLogger(), filterService ?? StubFilterService(),
               TestHelper.CreateIgnoreLimits(ctx, dateTime ?? StubDateTime(), cache));

    private static ParsedEvent MakeParsedEvent(string fingerprint, string? message = null) => new()
    {
        EventId = Guid.NewGuid().ToString("N"),
        Timestamp = DateTime.UtcNow,
        ReceivedAt = DateTime.UtcNow,
        Platform = Platform.CSharp,
        Level = Severity.Error,
        RawJson = "{}",
        NormalizedMessage = message ?? "Test error",
        Fingerprint = fingerprint,
    };

    // ── BulkGetOrCreateIssuesAsync ────────────────────────────────────────────

    [Fact]
    public async Task BulkGetOrCreate_NewFingerprint_CreatesIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var service = Create(ctx);
        var fingerprint = Guid.NewGuid().ToString("N")[..32];
        var events = new[] { MakeParsedEvent(fingerprint) }.GroupBy(e => e.Fingerprint!);

        var result = await service.BulkGetOrCreateIssuesAsync(project, events);

        result.Should().HaveCount(1);
        result[0].ProjectId.Should().Be(project.Id);
        result[0].Fingerprint.Should().Be(fingerprint);
        result[0].Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task BulkGetOrCreate_ExistingFingerprint_ReturnsExistingIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var existing = await TestHelper.CreateIssueAsync(ctx, project.Id);

        await using var ctx2 = Ctx();
        var service = Create(ctx2);
        var events = new[] { MakeParsedEvent(existing.Fingerprint) }.GroupBy(e => e.Fingerprint!);

        var result = await service.BulkGetOrCreateIssuesAsync(project, events);

        result.Should().HaveCount(1);
        result[0].Id.Should().Be(existing.Id);
    }

    [Fact]
    public async Task BulkGetOrCreate_NewIssue_LogsCreatedActivity()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var activityLogger = StubActivityLogger();
        var service = Create(ctx, activityLogger: activityLogger);
        var fingerprint = Guid.NewGuid().ToString("N")[..32];
        var events = new[] { MakeParsedEvent(fingerprint) }.GroupBy(e => e.Fingerprint!);

        await service.BulkGetOrCreateIssuesAsync(project, events);

        // Activity is embedded in issue.Activities, not logged separately via activityLogger
        await using var verifyCtx = Ctx();
        var issue = verifyCtx.Issues.FirstOrDefault(i => i.Fingerprint == fingerprint);
        issue.Should().NotBeNull();
        var activity = verifyCtx.IssueActivities.FirstOrDefault(a => a.IssueId == issue!.Id && a.Action == IssueActivityAction.Created);
        activity.Should().NotBeNull();
    }

    [Fact]
    public async Task BulkGetOrCreate_CacheMiss_SetsIssueInCache()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var cache = MissCache();
        var service = Create(ctx, cache: cache);
        var fingerprint = Guid.NewGuid().ToString("N")[..32];
        var events = new[] { MakeParsedEvent(fingerprint) }.GroupBy(e => e.Fingerprint!);

        await service.BulkGetOrCreateIssuesAsync(project, events);

        cache.Received().Set(Arg.Is<Issue>(i => i.Fingerprint == fingerprint));
    }

    // ── UpdateIssueStatusAsync ────────────────────────────────────────────────

    [Fact]
    public async Task UpdateStatus_Resolved_PersistsStatus()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.Resolved);

        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.Status.Should().Be(IssueStatus.Resolved);
    }

    [Fact]
    public async Task UpdateStatus_Ignored_PersistsStatus()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.Ignored);

        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.Status.Should().Be(IssueStatus.Ignored);
    }

    [Fact]
    public async Task UpdateStatus_Resolved_LogsActivity()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var user = await TestHelper.CreateUserAsync(ctx); // real user needed for ResolvedById FK
        var activityLogger = StubActivityLogger();

        await using var ctx2 = Ctx();
        var service = Create(ctx2, activityLogger: activityLogger);

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.Resolved, user.Id);

        await activityLogger.Received(1).LogActivityAsync(issue.Id, IssueActivityAction.Resolved, user.Id, Arg.Any<string?>(), Arg.Any<Dictionary<string, string>?>());
    }

    [Fact]
    public async Task UpdateStatus_Resolved_SetsResolvedAtAndCache()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var resolvedAt = new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var cache = MissCache();
        var service = Create(ctx, cache: cache, dateTime: StubDateTime(resolvedAt));

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.Resolved);

        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.ResolvedAt.Should().Be(resolvedAt);
        cache.Received().InvalidateAll();
    }

    // ── UpdateIssuePriorityAsync ──────────────────────────────────────────────

    [Fact]
    public async Task UpdatePriority_SetsPriority()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        await service.UpdateIssuePriorityAsync(issue.Id, Priority.High);

        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.Priority.Should().Be(Priority.High);
    }

    [Fact]
    public async Task UpdatePriority_Changed_LogsPriorityChangedActivity()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var activityLogger = StubActivityLogger();
        var service = Create(ctx, activityLogger: activityLogger);

        // Issue starts at Medium priority (from TestHelper); change to High
        await service.UpdateIssuePriorityAsync(issue.Id, Priority.High);

        await activityLogger.Received(1).LogActivityAsync(
            issue.Id, IssueActivityAction.PriorityChanged,
            Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<Dictionary<string, string>?>());
    }

    [Fact]
    public async Task UpdatePriority_SamePriority_DoesNotLogActivity()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id); // starts at Medium
        var activityLogger = StubActivityLogger();
        var service = Create(ctx, activityLogger: activityLogger);

        await service.UpdateIssuePriorityAsync(issue.Id, Priority.Medium);

        await activityLogger.DidNotReceive().LogActivityAsync(
            Arg.Any<int>(), IssueActivityAction.PriorityChanged,
            Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<Dictionary<string, string>?>());
    }

    // ── Linked tickets ────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_CarryTheTicketsOfEachIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var linked = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var unlinked = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.ExternalIssueLinks.Add(new ExternalIssueLink
        {
            IssueId = linked.Id, TrackerType = TrackerType.Jira, ExternalId = "SHOP-7",
            ExternalUrl = "https://acme.atlassian.net/browse/SHOP-7", ExternalStatus = "In Progress", CreatedAt = DateTime.UtcNow,
        });
        await ctx.SaveChangesAsync();

        var issues = (await Create(ctx).GetIssueSummariesAsync(project.Id, new IssueQueryParams())).Items.ToDictionary(i => i.Id);

        issues[linked.Id].ExternalLinks.Should().ContainSingle().Which.Should().Match<ExternalIssueLinkResponse>(l => l.ExternalId == "SHOP-7" && l.ExternalStatus == "In Progress");
        issues[unlinked.Id].ExternalLinks.Should().BeNull();
    }

    // ── DeleteIssueAsync ──────────────────────────────────────────────────────

    [Fact]
    public async Task Delete_ExistingIssue_RemovesFromDb()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.DeleteIssueAsync(issue.Id);

        result.Should().BeTrue();
        await using var verifyCtx = Ctx();
        verifyCtx.Issues.Any(i => i.Id == issue.Id).Should().BeFalse();
    }

    [Fact]
    public async Task Delete_NonExistentId_ReturnsFalse()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var result = await service.DeleteIssueAsync(int.MaxValue);

        result.Should().BeFalse();
    }

    // ── GetIssueSummariesAsync ────────────────────────────────────────────────

    [Fact]
    public async Task GetSummaries_ReturnsPagedResponse()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        for (int i = 0; i < 3; i++)
            await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams());

        result.Items.Should().HaveCount(3);
        result.TotalCount.Should().Be(3);
    }

    [Fact]
    public async Task GetSummaries_FilterByStatus_OnlyMatchingReturned()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var openIssue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var resolvedIssue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var toResolve = await ctx.Issues.FindAsync(resolvedIssue.Id);
        toResolve!.Status = IssueStatus.Resolved;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Status = IssueStatus.Open });

        result.Items.Should().HaveCount(1);
        result.Items[0].Id.Should().Be(openIssue.Id);
    }

    [Fact]
    public async Task GetSummaries_SortedByLastSeenDescending()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var now = DateTime.UtcNow;
        var older = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var newer = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var olderTracked = await ctx.Issues.FindAsync(older.Id);
        var newerTracked = await ctx.Issues.FindAsync(newer.Id);
        olderTracked!.LastSeen = now.AddHours(-2);
        newerTracked!.LastSeen = now;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { SortBy = IssueSortBy.LastSeen, SortDescending = true });

        result.Items[0].Id.Should().Be(newer.Id);
        result.Items[1].Id.Should().Be(older.Id);
    }

    [Fact]
    public async Task GetSummaries_SortedBySeverityDescending()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var warning = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var fatal = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(warning.Id))!.Level = Severity.Warning;
        (await ctx.Issues.FindAsync(fatal.Id))!.Level = Severity.Fatal;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { SortBy = IssueSortBy.Level, SortDescending = true });

        result.Items[0].Id.Should().Be(fatal.Id);
        result.Items[1].Id.Should().Be(warning.Id);
    }

    [Fact]
    public async Task GetSummaries_SortedBySeverityAscending()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var warning = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var fatal = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(warning.Id))!.Level = Severity.Warning;
        (await ctx.Issues.FindAsync(fatal.Id))!.Level = Severity.Fatal;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { SortBy = IssueSortBy.Level, SortDescending = false });

        result.Items[0].Id.Should().Be(warning.Id);
        result.Items[1].Id.Should().Be(fatal.Id);
    }

    [Fact]
    public async Task GetSummaries_SortedByPriorityAscending_PutsLowPriorityFirst()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var low = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var high = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(low.Id))!.Priority = Priority.Low;
        (await ctx.Issues.FindAsync(high.Id))!.Priority = Priority.High;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { SortBy = IssueSortBy.Priority, SortDescending = false });

        result.Items[0].Id.Should().Be(low.Id);
        result.Items[1].Id.Should().Be(high.Id);
    }

    [Fact]
    public async Task GetSummaries_SortedByPriorityDescending_PutsHighPriorityFirst()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var low = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var high = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(low.Id))!.Priority = Priority.Low;
        (await ctx.Issues.FindAsync(high.Id))!.Priority = Priority.High;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { SortBy = IssueSortBy.Priority, SortDescending = true });

        result.Items[0].Id.Should().Be(high.Id);
        result.Items[1].Id.Should().Be(low.Id);
    }

    [Fact]
    public async Task GetSummaries_Since_ExcludesOlderIssues_IncludesBoundary()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var boundary = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var older = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var atBoundary = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var newer = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(older.Id))!.LastSeen = boundary.AddDays(-5);
        (await ctx.Issues.FindAsync(atBoundary.Id))!.LastSeen = boundary;
        (await ctx.Issues.FindAsync(newer.Id))!.LastSeen = boundary.AddDays(5);
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Since = new DateTimeOffset(boundary, TimeSpan.Zero) });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([atBoundary.Id, newer.Id]);
    }

    [Fact]
    public async Task GetSummaries_Until_ExcludesNewerIssues_IncludesBoundary()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var boundary = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var older = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var atBoundary = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var newer = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(older.Id))!.LastSeen = boundary.AddDays(-5);
        (await ctx.Issues.FindAsync(atBoundary.Id))!.LastSeen = boundary;
        (await ctx.Issues.FindAsync(newer.Id))!.LastSeen = boundary.AddMinutes(1);
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Until = new DateTimeOffset(boundary, TimeSpan.Zero) });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo([older.Id, atBoundary.Id]);
    }

    [Fact]
    public async Task GetSummaries_SinceInPlusThreeOffset_MatchesSameUtcInstant()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var boundary = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var inRange = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var outOfRange = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(inRange.Id))!.LastSeen = boundary.AddHours(1);
        (await ctx.Issues.FindAsync(outOfRange.Id))!.LastSeen = boundary.AddHours(-1);
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        // 01:00+03:00 and 22:00Z on the previous day are the same instant
        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Since = new DateTimeOffset(2026, 1, 10, 4, 0, 0, TimeSpan.FromHours(3)) });

        result.Items.Should().ContainSingle(i => i.Id == inRange.Id);
    }

    [Fact]
    public async Task GetSummaries_WithoutDateRange_ReturnsAllIssues()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        for (int i = 0; i < 3; i++)
            await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams());

        result.Items.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetSummaries_SinceAfterUntil_Throws()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var since = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

        var act = () => service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Since = since, Until = since.AddDays(-1) });

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*Since*Until*");
    }

    [Fact]
    public async Task GetSummaries_RangeWiderThanMaxDays_Throws()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var since = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

        var act = () => service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Since = since, Until = since.AddDays(366) });

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*365*");
    }

    [Fact]
    public async Task GetSummaries_RangeOfExactlyMaxDays_IsAllowed()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var since = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { Since = since, Until = since.AddDays(365) });

        result.Items.Should().HaveCount(1);
    }

    // ── GetHistogramAsync ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetHistogram_NoEventBuckets_ReturnsAllZeros()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id, days: 7);

        result.Interval.Should().Be(TimeSpan.FromHours(6));
        result.Points.Should().HaveCount(28);
        result.Points.Should().AllSatisfy(p => p.Count.Should().Be(0));
    }

    [Fact]
    public async Task GetHistogram_WithBuckets_ReturnsDailyCount()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var today = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc); // matches StubDateTime default
        ctx.EventBuckets.Add(new EventBucket
        {
            IssueId = issue.Id,
            BucketStart = today,
            Count = 5,
        });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id, days: 7);

        result.Points.Should().HaveCount(28);
        // today is the last day of the window
        result.Points.TakeLast(4).Sum(p => p.Count).Should().Be(5);
    }

    // ── GetIssueByIdAsync ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetById_NotFound_ReturnsNull()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var result = await service.GetIssueByIdAsync(int.MaxValue);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetById_Found_ReturnsIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        await using var ctx2 = Ctx();
        var service = Create(ctx2);

        var result = await service.GetIssueByIdAsync(issue.Id);

        result.Should().NotBeNull();
        result!.Id.Should().Be(issue.Id);
    }

    // ── GetSimilarIssuesAsync ─────────────────────────────────────────────────

    [Fact]
    public async Task GetSimilarIssues_NoMatches_ReturnsEmpty()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.GetSimilarIssuesAsync(issue.Id);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSimilarIssues_SameExceptionTypeAndTitle_ReturnsSimilar()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        // Create two issues with the same ExceptionType and Title
        var issue1 = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var issue2 = await TestHelper.CreateIssueAsync(ctx, project.Id);

        // Make them share the same ExceptionType and Title
        var t1 = await ctx.Issues.FindAsync(issue1.Id);
        var t2 = await ctx.Issues.FindAsync(issue2.Id);
        var sharedType = $"SimilarEx_{Guid.NewGuid():N}";
        var sharedTitle = $"Title_{Guid.NewGuid():N}";
        t1!.ExceptionType = sharedType;
        t1.Title = sharedTitle;
        t2!.ExceptionType = sharedType;
        t2.Title = sharedTitle;
        await ctx.SaveChangesAsync();

        await using var ctx2 = Ctx();
        var service = Create(ctx2);

        var result = await service.GetSimilarIssuesAsync(issue1.Id);

        result.Should().ContainSingle(i => i.Id == issue2.Id);
    }

    // ── RecordPageViewAsync ───────────────────────────────────────────────────

    [Fact]
    public async Task RecordPageView_NewView_CreatesRecord()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var service = Create(ctx);

        await service.RecordPageViewAsync(user.Id, project.Id, PageType.Issues);

        await using var verifyCtx = Ctx();
        var view = verifyCtx.UserPageViews.FirstOrDefault(v =>
            v.UserId == user.Id && v.ProjectId == project.Id && v.PageType == PageType.Issues);
        view.Should().NotBeNull();
    }

    [Fact]
    public async Task RecordPageView_ExistingView_UpdatesLastViewedAt()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var oldTime = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        ctx.UserPageViews.Add(new UserPageView
        {
            UserId = user.Id,
            ProjectId = project.Id,
            PageType = PageType.Issues,
            LastViewedAt = oldTime,
        });
        await ctx.SaveChangesAsync();

        var newTime = new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        await using var ctx2 = Ctx();
        var service = Create(ctx2, dateTime: StubDateTime(newTime));

        await service.RecordPageViewAsync(user.Id, project.Id, PageType.Issues);

        await using var verifyCtx = Ctx();
        var view = verifyCtx.UserPageViews.First(v =>
            v.UserId == user.Id && v.ProjectId == project.Id && v.PageType == PageType.Issues);
        view.LastViewedAt.Should().Be(newTime);
    }

    // ── GetBulkHistogramsAsync ────────────────────────────────────────────────

    [Fact]
    public async Task GetBulkHistograms_EmptyInput_ReturnsEmpty()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var result = await service.GetBulkHistogramsAsync([]);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetBulkHistograms_MultipleIssues_ReturnsAllKeys()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue1 = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var issue2 = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var today = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc); // matches StubDateTime default
        ctx.EventBuckets.AddRange(
            new EventBucket { IssueId = issue1.Id, BucketStart = today, Count = 3 },
            new EventBucket { IssueId = issue2.Id, BucketStart = today, Count = 7 }
        );
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetBulkHistogramsAsync([issue1.Id, issue2.Id], days: 7);

        result.Should().ContainKey(issue1.Id);
        result.Should().ContainKey(issue2.Id);
        result[issue1.Id].Points.TakeLast(4).Sum(p => p.Count).Should().Be(3);
        result[issue2.Id].Points.TakeLast(4).Sum(p => p.Count).Should().Be(7);
    }

    [Fact]
    public async Task GetHistogram_SevenDays_CoversWindowAndCarriesInterval()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id, days: 7);

        result.From.Should().Be(new DateTimeOffset(2025, 5, 26, 0, 0, 0, TimeSpan.Zero));
        result.To.Should().Be(new DateTimeOffset(2025, 6, 2, 0, 0, 0, TimeSpan.Zero));
        result.Interval.Should().Be(TimeSpan.FromHours(6));
        result.Points.Should().HaveCount(28);
        result.Points.Select(p => p.Start).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task GetHistogram_ExplicitHourGranularity_ReturnsHourlyBuckets()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(new EventBucket
        {
            IssueId = issue.Id,
            BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc),
            Count = 4,
        });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id, days: 2, TimeSeriesGranularity.Hour);

        result.Interval.Should().Be(TimeSpan.FromHours(1));
        result.Points.Should().HaveCount(48);
        result.Points
            .Single(p => p.Start == new DateTimeOffset(2025, 5, 31, 22, 0, 0, TimeSpan.Zero))
            .Count.Should().Be(4);
    }

    [Fact]
    public async Task GetHistogram_SingleDay_CoversTheLast24Hours()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var currentHour = (await service.GetHistogramAsync(issue.Id, days: 1)).Points[^1].Start;
        ctx.EventBuckets.AddRange(
            new EventBucket { IssueId = issue.Id, BucketStart = currentHour.AddHours(-23).UtcDateTime, Count = 4 },
            new EventBucket { IssueId = issue.Id, BucketStart = currentHour.AddHours(-24).UtcDateTime, Count = 9 });
        await ctx.SaveChangesAsync();

        var result = await service.GetHistogramAsync(issue.Id, days: 1);

        result.Points.Should().HaveCount(24);
        result.Points[0].Count.Should().Be(4);
        result.Points.Sum(p => p.Count).Should().Be(4);
    }

    [Fact]
    public async Task GetHistogram_SparseBuckets_StillCoversEveryDay()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.AddRange(
            new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 20, 0, 0, 0, DateTimeKind.Utc), Count = 2 },
            new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 0, 0, 0, DateTimeKind.Utc), Count = 6 }
        );
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id, days: 14);

        result.Points.Should().HaveCount(14);
        result.Points.Select(p => p.Start).Should().BeInAscendingOrder();
        result.Points.Should().Contain(p => p.Count == 0);
        result.Points.Sum(p => p.Count).Should().Be(8);
    }

    [Fact]
    public async Task GetHistogram_DefaultFourteenDays_MatchesPreviousDailyNumbers()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.AddRange(
            new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 19, 0, 0, 0, DateTimeKind.Utc), Count = 11 },
            new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 19, 9, 0, 0, DateTimeKind.Utc), Count = 4 },
            new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 30, 0, 0, 0, DateTimeKind.Utc), Count = 1 }
        );
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id);

        result.Points.Should().HaveCount(14);
        result.Points.Select(p => p.Count).Should().Equal(15, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0);
    }

    [Fact]
    public async Task GetHistogram_NinetyDays_DoesNotScaleWithDaysTimesBuckets()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        for (int d = 0; d < 90; d++)
        {
            for (int h = 0; h < 24; h += 6)
            {
                ctx.EventBuckets.Add(new EventBucket
                {
                    IssueId = issue.Id,
                    BucketStart = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(-d).AddHours(h),
                    Count = 1,
                });
            }
        }
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetHistogramAsync(issue.Id, days: 90);

        result.Points.Should().HaveCount(90);
        result.Points.Should().AllSatisfy(p => p.Count.Should().Be(4));
    }

    [Fact]
    public async Task GetBulkHistograms_IssueWithNoBuckets_GetsZeroFilledSeries()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var withData = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var withoutData = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(new EventBucket
        {
            IssueId = withData.Id,
            BucketStart = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            Count = 9,
        });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetBulkHistogramsAsync([withData.Id, withoutData.Id], days: 7);

        result.Should().HaveCount(2);
        result[withData.Id].Points.Should().HaveCount(28);
        result[withData.Id].Points.TakeLast(4).Sum(p => p.Count).Should().Be(9);
        result[withoutData.Id].Points.Should().HaveCount(28);
        result[withoutData.Id].Points.Should().AllSatisfy(p => p.Count.Should().Be(0));
    }

    [Fact]
    public async Task GetBulkHistograms_AllIssuesShareTheSameWindow()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue1 = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var issue2 = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var result = await service.GetBulkHistogramsAsync([issue1.Id, issue2.Id], days: 30);

        result[issue1.Id].From.Should().Be(result[issue2.Id].From);
        result[issue1.Id].To.Should().Be(result[issue2.Id].To);
        result[issue1.Id].Points.Select(p => p.Start)
            .Should().Equal(result[issue2.Id].Points.Select(p => p.Start));
    }

    // ── UpdateStatus / UpdatePriority — missing issue throws ─────────────────

    [Fact]
    public async Task UpdateStatus_IssueMissing_Throws()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var act = () => service.UpdateIssueStatusAsync(int.MaxValue, IssueStatus.Resolved);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task UpdatePriority_IssueMissing_Throws()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var act = () => service.UpdateIssuePriorityAsync(int.MaxValue, Priority.High);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GetSummaries_SortedByLastSeenAscending()
    {
        // Line 166-167: SortDescending conditional — ascending must sort oldest first.
        // With negation mutation: ascending becomes descending → newest would be first → test fails.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var now = DateTime.UtcNow;
        var older = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var newer = await TestHelper.CreateIssueAsync(ctx, project.Id);
        (await ctx.Issues.FindAsync(older.Id))!.LastSeen = now.AddHours(-2);
        (await ctx.Issues.FindAsync(newer.Id))!.LastSeen = now;
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var result = await service.GetIssueSummariesAsync(project.Id,
            new IssueQueryParams { SortBy = IssueSortBy.LastSeen, SortDescending = false });

        result.Items[0].Id.Should().Be(older.Id);
        result.Items[1].Id.Should().Be(newer.Id);
    }

    [Fact]
    public async Task GetSummaries_Page2_ReturnsCorrectItems()
    {
        // Line 175: Skip((page - 1) * pageSize). Page 2 must skip first pageSize items.
        // With (page) * pageSize mutation: page 2 would skip 6 items → returns nothing (only 5 total).
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        for (int i = 0; i < 5; i++)
            await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var page1 = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams { Page = 1, PageSize = 3 });
        var page2 = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams { Page = 2, PageSize = 3 });

        page1.Items.Should().HaveCount(3);
        page2.Items.Should().HaveCount(2);
        page1.Items.Select(i => i.Id).Should().NotIntersectWith(page2.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetSummaries_MergeSet_ExcludesNonPrimaryMembers()
    {
        // Line 116: MergeSetId == null || MergeSet!.PrimaryIssueId == i.Id
        // Non-primary merge-set members must be excluded.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var primary = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var secondary = await TestHelper.CreateIssueAsync(ctx, project.Id);

        // Create a merge set (mirrors MergeSetService.CreateAsync order)
        var mergeSet = new MergeSet
        {
            ProjectId = project.Id,
            PrimaryIssueId = primary.Id,
            CreatedAt = DateTime.UtcNow,
            FirstSeen = primary.FirstSeen,
            LastSeen = primary.LastSeen,
            OccurrenceCount = 2,
            Level = Severity.Error,
        };
        ctx.MergeSets.Add(mergeSet);
        await ctx.SaveChangesAsync();

        (await ctx.Issues.FindAsync(primary.Id))!.MergeSetId = mergeSet.Id;
        (await ctx.Issues.FindAsync(secondary.Id))!.MergeSetId = mergeSet.Id;
        await ctx.SaveChangesAsync();

        await using var ctx2 = Ctx();
        var service = Create(ctx2);
        var result = await service.GetIssueSummariesAsync(project.Id, new IssueQueryParams());

        result.Items.Should().ContainSingle(i => i.Id == primary.Id);
        result.Items.Should().NotContain(i => i.Id == secondary.Id);
    }

    [Fact]
    public async Task UpdateStatus_ResolvedInFuture_SetsResolvedReleaseId()
    {
        // Lines 195-203: ResolvedInFuture branch — assigns ResolvedInReleaseId from latest release.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, $"rel-{Guid.NewGuid():N}");
        var service = Create(ctx);

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.ResolvedInFuture);

        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.Status.Should().Be(IssueStatus.ResolvedInFuture);
        updated.ResolvedAt.Should().NotBeNull();
        updated.ResolvedInReleaseId.Should().Be(release.Id);
    }

    [Fact]
    public async Task UpdateStatus_Reopen_ClearsResolvedFields()
    {
        // Lines 205-217: Open/reopen branch — must clear ResolvedAt, ResolvedById, ResolvedInReleaseId.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.Resolved, user.Id);

        await using var ctx2 = Ctx();
        var service2 = Create(ctx2);
        await service2.UpdateIssueStatusAsync(issue.Id, IssueStatus.Open, user.Id);

        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.Status.Should().Be(IssueStatus.Open);
        updated.ResolvedAt.Should().BeNull();
        updated.ResolvedById.Should().BeNull();
    }

    [Fact]
    public async Task CompleteReopening_OpensMergedIssues_AndLogsAll()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issues = new List<Issue>();
        for (var i = 0; i < 3; i++)
        {
            var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
            issue.Status = IssueStatus.Resolved;
            issue.ResolvedAt = DateTime.UtcNow;
            issues.Add(issue);
        }
        var mergeSet = new MergeSet { ProjectId = project.Id, PrimaryIssueId = issues[1].Id, CreatedAt = DateTime.UtcNow };
        ctx.MergeSets.Add(mergeSet);
        await ctx.SaveChangesAsync();
        issues[0].MergeSetId = issues[1].MergeSetId = mergeSet.Id;
        issues[0].Status = IssueStatus.Open;
        issues[0].ResolvedAt = null;
        issues[0].CameBackAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync();
        var cache = MissCache();

        await Create(ctx, cache, activityLogger: new IssueActivityService(ctx, StubDateTime())).CompleteReopeningAsync([issues[0]]);

        await using var verify = Ctx();
        var merged = await verify.Issues.Include(i => i.Activities).SingleAsync(i => i.Id == issues[1].Id);
        merged.Status.Should().Be(IssueStatus.Open);
        merged.ResolvedAt.Should().BeNull();
        merged.CameBackAt.Should().NotBeNull();
        merged.Activities.Should().ContainSingle(a => a.Action == IssueActivityAction.Unresolved);
        (await verify.IssueActivities.CountAsync(a => a.IssueId == issues[0].Id)).Should().Be(1);
        (await verify.Issues.SingleAsync(i => i.Id == issues[2].Id)).Status.Should().Be(IssueStatus.Resolved);
        cache.Received().InvalidateAll();
    }

    [Fact]
    public async Task UpdateStatus_MergeSetMember_PropagatesStatusToAllMembers()
    {
        // Line 233: if (issue.MergeSetId.HasValue) → propagate status to other merge-set members.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var primary = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var secondary = await TestHelper.CreateIssueAsync(ctx, project.Id);

        var mergeSet = new MergeSet
        {
            ProjectId = project.Id, PrimaryIssueId = primary.Id,
            CreatedAt = DateTime.UtcNow, FirstSeen = primary.FirstSeen,
            LastSeen = primary.LastSeen, OccurrenceCount = 2, Level = Severity.Error,
        };
        ctx.MergeSets.Add(mergeSet);
        await ctx.SaveChangesAsync();
        (await ctx.Issues.FindAsync(primary.Id))!.MergeSetId = mergeSet.Id;
        (await ctx.Issues.FindAsync(secondary.Id))!.MergeSetId = mergeSet.Id;
        await ctx.SaveChangesAsync();

        await using var ctx2 = Ctx();
        var service = Create(ctx2);
        await service.UpdateIssueStatusAsync(primary.Id, IssueStatus.Resolved);

        await using var verifyCtx = Ctx();
        var secondaryUpdated = await verifyCtx.Issues.FindAsync(secondary.Id);
        secondaryUpdated!.Status.Should().Be(IssueStatus.Resolved);
    }

    // ── UpdateStatus ignoreFutureEvents ──────────────────────────────────────

    [Fact]
    public async Task UpdateStatus_IgnoreFutureEvents_CreatesFilter()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        // Pre-create a real EventFilter row so the FK constraint is satisfied when the service saves
        var realFilter = new Domain.Entities.EventFilter
        {
            ProjectId = project.Id,
            Field = "fingerprint",
            Operator = Domain.Enums.FilterOperator.Equals,
            Value = issue.Fingerprint,
            Action = Domain.Enums.FilterAction.Reject,
        };
        ctx.EventFilters.Add(realFilter);
        await ctx.SaveChangesAsync();

        var filterService = StubFilterService();
        filterService.CreateFilterAsync(Arg.Any<int>(), Arg.Any<Application.Models.Filters.CreateFilterRequest>())
            .Returns(new Application.Models.Filters.EventFilterResponse(
                Id: realFilter.Id, ProjectId: project.Id, Field: "fingerprint",
                Operator: Domain.Enums.FilterOperator.Equals, Value: issue.Fingerprint,
                Action: Domain.Enums.FilterAction.Reject, Enabled: true,
                Priority: 0, Description: null, CreatedAt: DateTime.UtcNow));

        await using var ctx2 = Ctx();
        var service = Create(ctx2, filterService: filterService);

        await service.UpdateIssueStatusAsync(issue.Id, IssueStatus.Ignored, ignoreFutureEvents: true);

        await filterService.Received(1).CreateFilterAsync(
            project.Id,
            Arg.Is<Application.Models.Filters.CreateFilterRequest>(r => r.Value == issue.Fingerprint));
        await using var verifyCtx = Ctx();
        var updated = await verifyCtx.Issues.FindAsync(issue.Id);
        updated!.IgnoreFilterId.Should().Be(realFilter.Id);
    }
}
