using Sigil.Application.Interfaces;
using Sigil.Application.Models.Common;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Shared;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class EventServiceTests(TestDatabaseFixture fixture)
{
    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static ICompressionService StubCompression()
    {
        var comp = Substitute.For<ICompressionService>();
        comp.CompressString(Arg.Any<string>()).Returns(x => System.Text.Encoding.UTF8.GetBytes(x.Arg<string>()));
        comp.DecompressToString(Arg.Any<byte[]>()).Returns(x => System.Text.Encoding.UTF8.GetString(x.Arg<byte[]>()));
        return comp;
    }

    private static IDateTime StubDateTime()
    {
        var dt = Substitute.For<IDateTime>();
        dt.UtcNow.Returns(new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        return dt;
    }

    private static EventService Create(SigilDbContext ctx, ICompressionService? compression = null, IProjectAccessService? access = null)
        => new(ctx, compression ?? StubCompression(), StubDateTime(), Substitute.For<ISourceMapService>(),
            access ?? new StubProjectAccessService());

    private static ParsedEvent MakeEvent(string? release = null, ParsedEventUser? user = null,
        Dictionary<string, string>? tags = null, List<ParsedStackFrame>? frames = null,
        string rawJson = "{}", DateTime? timestamp = null) => new()
    {
        EventId = Guid.NewGuid().ToString("N"),
        Timestamp = timestamp ?? DateTime.UtcNow,
        ReceivedAt = DateTime.UtcNow,
        Platform = Platform.CSharp,
        Level = Severity.Error,
        RawJson = rawJson,
        Release = release,
        User = user,
        Tags = tags,
        Stacktrace = frames ?? [],
    };

    // ── GetProjectEventSeriesAsync ───────────────────────────────────────────

    private static readonly DateTime SeriesNow = new(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ProjectSeries_CountsBucketsAcrossEveryIssueOfTheProject()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var first = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var second = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = first.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = second.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 4 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = first.Id, BucketStart = new DateTime(2025, 5, 31, 23, 0, 0, DateTimeKind.Utc), Count = 5 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var series = await service.GetProjectEventSeriesAsync(project.Id, 7);

        series.Points.Sum(p => p.Count).Should().Be(12);
    }

    [Fact]
    public async Task ProjectSeries_ExcludesTheBucketsOfAnotherProject()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var other = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var otherIssue = await TestHelper.CreateIssueAsync(ctx, other.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = otherIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 9 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var series = await service.GetProjectEventSeriesAsync(project.Id, 7);

        series.Points.Sum(p => p.Count).Should().Be(3);
    }

    [Fact]
    public async Task ProjectSeries_ExcludesBucketsOutsideTheWindow()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 20, 22, 0, 0, DateTimeKind.Utc), Count = 7 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var series = await service.GetProjectEventSeriesAsync(project.Id, 7);

        series.Points.Sum(p => p.Count).Should().Be(3);
    }

    [Fact]
    public async Task ProjectSeries_WithoutEvents_ReturnsAGapFreeSeriesOfZeroes()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var service = Create(ctx);

        var series = await service.GetProjectEventSeriesAsync(project.Id, 1);

        series.Points.Should().NotBeEmpty();
        series.Points.Should().OnlyContain(p => p.Count == 0);
    }

    [Fact]
    public async Task ProjectSeries_DailyGranularity_SumsTheHourlyBucketsIntoOneDay()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 10, 0, 0, DateTimeKind.Utc), Count = 2 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 11, 0, 0, DateTimeKind.Utc), Count = 3 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var series = await service.GetProjectEventSeriesAsync(project.Id, 7, TimeSeriesGranularity.Day);

        var day = series.Points.Single(p => p.Start == new DateTimeOffset(new DateTime(2025, 5, 31, 0, 0, 0, DateTimeKind.Utc), TimeSpan.Zero));
        day.Count.Should().Be(5);
    }

    [Fact]
    public async Task ProjectSeries_EndsAtNow()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var service = Create(ctx);

        var series = await service.GetProjectEventSeriesAsync(project.Id, 1);

        series.To.Should().Be(new DateTimeOffset(SeriesNow, TimeSpan.Zero));
    }

    // ── Series of a date range ───────────────────────────────────────────────

    private static EventBucket Bucket(int issueId, DateTime start, int count) =>
        new() { IssueId = issueId, BucketStart = DateTime.SpecifyKind(start, DateTimeKind.Utc), Count = count };

    private static DateTimeOffset Utc(int year, int month, int day, int hour = 0, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public async Task RangeSeries_CountsOnlyTheEventsBetweenBothEnds()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.AddRange(
            Bucket(issue.Id, new DateTime(2025, 5, 9, 23, 0, 0), 100),
            Bucket(issue.Id, new DateTime(2025, 5, 10, 8, 0, 0), 3),
            Bucket(issue.Id, new DateTime(2025, 5, 12, 8, 0, 0), 4),
            Bucket(issue.Id, new DateTime(2025, 5, 13, 1, 0, 0), 100));
        await ctx.SaveChangesAsync();

        var series = await Create(ctx).GetProjectEventSeriesAsync(project.Id, new DateRange(Utc(2025, 5, 10), Utc(2025, 5, 12, 23, 59)));

        series.Points.Sum(p => p.Count).Should().Be(7);
    }

    [Fact]
    public async Task RangeSeries_CountsTheWholeHourTheRangeStartsIn()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(Bucket(issue.Id, new DateTime(2025, 5, 31, 8, 0, 0), 3));
        await ctx.SaveChangesAsync();

        var series = await Create(ctx).GetProjectEventSeriesAsync(project.Id, new DateRange(Utc(2025, 5, 31, 8, 30), null));

        series.Points.Sum(p => p.Count).Should().Be(3);
    }

    [Fact]
    public async Task RangeSeries_WithoutARange_ReachesBackToTheFirstEvent()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.AddRange(
            Bucket(issue.Id, new DateTime(2025, 2, 3, 4, 0, 0), 2),
            Bucket(issue.Id, new DateTime(2025, 5, 31, 4, 0, 0), 5));
        await ctx.SaveChangesAsync();

        var series = await Create(ctx).GetProjectEventSeriesAsync(project.Id, DateRange.Empty);

        series.Points.Sum(p => p.Count).Should().Be(7);
        series.From.Should().BeOnOrAfter(Utc(2025, 1, 27)).And.BeOnOrBefore(Utc(2025, 2, 3, 4));
    }

    [Fact]
    public async Task RangeSeries_HourlyOverAYear_FallsBackToAWidthThatFits()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        var series = await Create(ctx).GetProjectEventSeriesAsync(project.Id,
            new DateRange(Utc(2024, 6, 10), Utc(2025, 5, 31)), TimeSeriesGranularity.Hour);

        series.Points.Count.Should().BeLessThan(400);
    }

    [Fact]
    public async Task RangeSeries_ReversedRange_IsRejected()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var service = Create(ctx);

        var act = () => service.GetProjectEventSeriesAsync(project.Id, new DateRange(Utc(2025, 5, 12), Utc(2025, 5, 10)));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task IssueRangeSeries_LeavesOutTheOtherIssuesOfTheProject()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var other = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.AddRange(
            Bucket(issue.Id, new DateTime(2025, 5, 31, 4, 0, 0), 2),
            Bucket(other.Id, new DateTime(2025, 5, 31, 4, 0, 0), 9));
        await ctx.SaveChangesAsync();

        var series = await Create(ctx, access: new StubProjectAccessService(project.Id)).GetIssueEventSeriesAsync(issue.Id, DateRange.Empty);

        series.Points.Sum(p => p.Count).Should().Be(2);
    }

    [Fact]
    public async Task IssueRangeSeries_OfAProjectTheCallerCannotSee_CountsNothing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(Bucket(issue.Id, new DateTime(2025, 5, 31, 4, 0, 0), 2));
        await ctx.SaveChangesAsync();

        var series = await Create(ctx).GetIssueEventSeriesAsync(issue.Id, DateRange.Empty);

        series.Points.Sum(p => p.Count).Should().Be(0);
    }

    // ── GetDashboardEventSeriesAsync / GetBulkProjectEventSeriesAsync ───────

    [Fact]
    public async Task DashboardSeries_SumsTheBucketsOfEveryVisibleProject()
    {
        await using var ctx = Ctx();
        var first = await TestHelper.CreateProjectAsync(ctx);
        var second = await TestHelper.CreateProjectAsync(ctx);
        var firstIssue = await TestHelper.CreateIssueAsync(ctx, first.Id);
        var secondIssue = await TestHelper.CreateIssueAsync(ctx, second.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = firstIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = secondIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 4 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx, access: new StubProjectAccessService(first.Id, second.Id));

        var series = await service.GetDashboardEventSeriesAsync(7);

        series.Points.Sum(p => p.Count).Should().Be(7);
    }

    [Fact]
    public async Task DashboardSeries_ExcludesTheProjectsThatAreNotVisible()
    {
        await using var ctx = Ctx();
        var visible = await TestHelper.CreateProjectAsync(ctx);
        var hidden = await TestHelper.CreateProjectAsync(ctx);
        var visibleIssue = await TestHelper.CreateIssueAsync(ctx, visible.Id);
        var hiddenIssue = await TestHelper.CreateIssueAsync(ctx, hidden.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = visibleIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = hiddenIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 9 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx, access: new StubProjectAccessService(visible.Id));

        var series = await service.GetDashboardEventSeriesAsync(7);

        series.Points.Sum(p => p.Count).Should().Be(3);
    }

    [Fact]
    public async Task DashboardSeries_WithoutAVisibleProject_IsEmpty()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx);

        var series = await service.GetDashboardEventSeriesAsync(7);

        series.Points.Should().BeEmpty();
    }

    [Fact]
    public async Task BulkProjectSeries_ReturnsOneSeriesForEveryVisibleProject()
    {
        await using var ctx = Ctx();
        var withEvents = await TestHelper.CreateProjectAsync(ctx);
        var withoutEvents = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, withEvents.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 6 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx, access: new StubProjectAccessService(withEvents.Id, withoutEvents.Id));

        var series = await service.GetBulkProjectEventSeriesAsync(7);

        series.Keys.Should().BeEquivalentTo([withEvents.Id, withoutEvents.Id]);
        series[withEvents.Id].Points.Sum(p => p.Count).Should().Be(6);
        series[withoutEvents.Id].Points.Should().NotBeEmpty();
        series[withoutEvents.Id].Points.Should().OnlyContain(p => p.Count == 0);
    }

    [Fact]
    public async Task BulkProjectSeries_KeepsTheBucketsOfEachProjectApart()
    {
        await using var ctx = Ctx();
        var first = await TestHelper.CreateProjectAsync(ctx);
        var second = await TestHelper.CreateProjectAsync(ctx);
        var firstIssue = await TestHelper.CreateIssueAsync(ctx, first.Id);
        var secondIssue = await TestHelper.CreateIssueAsync(ctx, second.Id);
        ctx.EventBuckets.Add(new EventBucket { IssueId = firstIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 3 });
        ctx.EventBuckets.Add(new EventBucket { IssueId = secondIssue.Id, BucketStart = new DateTime(2025, 5, 31, 22, 0, 0, DateTimeKind.Utc), Count = 4 });
        await ctx.SaveChangesAsync();
        var service = Create(ctx, access: new StubProjectAccessService(first.Id, second.Id));

        var series = await service.GetBulkProjectEventSeriesAsync(7);

        series[first.Id].Points.Sum(p => p.Count).Should().Be(3);
        series[second.Id].Points.Sum(p => p.Count).Should().Be(4);
    }

    // ── FindExistingEventIdsAsync ─────────────────────────────────────────────

    [Fact]
    public async Task FindExisting_EmptyInput_ReturnsEmpty()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var result = await service.FindExistingEventIdsAsync([]);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task FindExisting_NoMatchingIds_ReturnsEmpty()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var service = Create(ctx);

        var result = await service.FindExistingEventIdsAsync(["nonexistent-id"]);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task FindExisting_AllMatch_ReturnsAll()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var evt1 = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var evt2 = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var service = Create(ctx);

        var result = await service.FindExistingEventIdsAsync([evt1.EventId, evt2.EventId]);

        result.Should().BeEquivalentTo([evt1.EventId, evt2.EventId]);
    }

    [Fact]
    public async Task FindExisting_PartialMatch_ReturnsOnlyMatching()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var service = Create(ctx);

        var result = await service.FindExistingEventIdsAsync([evt.EventId, "missing-id"]);

        result.Should().ContainSingle().Which.Should().Be(evt.EventId);
    }

    // ── BulkCreateEventsEntities + SaveEventsAsync ───────────────────────────

    [Fact]
    public async Task BulkCreate_SimpleEvent_EntityFieldsMapped()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var timestamp = new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var parsedEvent = MakeEvent(timestamp: timestamp);

        service.BulkCreateEventsEntities([parsedEvent], project, issue, [], [], []);
        await service.SaveEventsAsync();

        await using var verifyCtx = Ctx();
        var saved = verifyCtx.Events.FirstOrDefault(e => e.EventId == parsedEvent.EventId);
        saved.Should().NotBeNull();
        saved!.ProjectId.Should().Be(project.Id);
        saved.IssueId.Should().Be(issue.Id);
        saved.Level.Should().Be(Severity.Error);
        saved.Timestamp.Should().Be(timestamp);
    }

    [Fact]
    public async Task BulkCreate_WithRelease_ReleaseFkSet()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, "1.0.0");
        var service = Create(ctx);
        var parsedEvent = MakeEvent(release: "1.0.0");

        service.BulkCreateEventsEntities([parsedEvent], project, issue,
            releases: new Dictionary<string, Release> { ["1.0.0"] = release },
            users: [],
            tagValues: []);
        await service.SaveEventsAsync();

        await using var verifyCtx = Ctx();
        var saved = verifyCtx.Events.FirstOrDefault(e => e.EventId == parsedEvent.EventId);
        saved!.ReleaseId.Should().Be(release.Id);
    }

    [Fact]
    public async Task BulkCreate_WithUser_UserFkSet()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var eventUser = await TestHelper.CreateEventUserAsync(ctx, project.Id, "user123");
        var service = Create(ctx);
        var parsedEvent = MakeEvent(user: new ParsedEventUser { UniqueIdentifier = eventUser.UniqueIdentifier });

        service.BulkCreateEventsEntities([parsedEvent], project, issue,
            releases: [],
            users: new Dictionary<string, EventUser> { [eventUser.UniqueIdentifier] = eventUser },
            tagValues: []);
        await service.SaveEventsAsync();

        await using var verifyCtx = Ctx();
        var saved = verifyCtx.Events.FirstOrDefault(e => e.EventId == parsedEvent.EventId);
        saved!.UserId.Should().Be(eventUser.UniqueIdentifier);
    }

    [Fact]
    public async Task BulkCreate_WithStackFrames_FramesPersisted()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var frames = new List<ParsedStackFrame>
        {
            new() { Function = "MyApp.Foo.Bar", Filename = "Foo.cs", LineNumber = 42, InApp = true },
            new() { Function = "System.Threading.Thread.Start", InApp = false },
        };
        var parsedEvent = MakeEvent(frames: frames);

        service.BulkCreateEventsEntities([parsedEvent], project, issue, [], [], []);
        await service.SaveEventsAsync();

        await using var verifyCtx = Ctx();
        var saved = verifyCtx.Events
            .Where(e => e.EventId == parsedEvent.EventId)
            .Select(e => e.Id)
            .FirstOrDefault();
        var savedFrames = verifyCtx.StackFrames.Where(f => f.EventId == saved).ToList();
        savedFrames.Should().HaveCount(2);
        savedFrames.Should().ContainSingle(f => f.Function == "MyApp.Foo.Bar" && f.InApp);
    }

    [Fact]
    public async Task BulkCreate_RawJsonCompressed_StoredAsBytes()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var compression = StubCompression();
        var service = Create(ctx, compression);
        var parsedEvent = MakeEvent(rawJson: "{\"test\":true}");

        service.BulkCreateEventsEntities([parsedEvent], project, issue, [], [], []);
        await service.SaveEventsAsync();

        compression.Received().CompressString("{\"test\":true}");
    }

    [Fact]
    public async Task BulkCreate_MultipleEvents_AllPersisted()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);
        var events = new List<ParsedEvent> { MakeEvent(), MakeEvent(), MakeEvent() };

        service.BulkCreateEventsEntities(events, project, issue, [], [], []);
        await service.SaveEventsAsync();

        await using var verifyCtx = Ctx();
        foreach (var evt in events)
            verifyCtx.Events.Any(e => e.EventId == evt.EventId).Should().BeTrue();
    }

    // ── GetEventByIdAsync ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetById_NotFound_ReturnsNull()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var result = await service.GetEventByIdAsync(long.MaxValue);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetById_IncludeStackFrames_FramesLoaded()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        await TestHelper.CreateStackFrameAsync(ctx, evt.Id, "MyApp.Test", inApp: true);
        var service = Create(ctx);

        var result = await service.GetEventByIdAsync(evt.Id, includeStackFrames: true);

        result.Should().NotBeNull();
        result!.StackFrames.Should().HaveCount(1);
        result.StackFrames.First().Function.Should().Be("MyApp.Test");
    }

    [Fact]
    public async Task GetById_ExcludeStackFrames_FramesNotLoaded()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        await TestHelper.CreateStackFrameAsync(ctx, evt.Id, "MyApp.Test");

        // Fresh context: no identity-map cache from the setup queries
        await using var ctx2 = Ctx();
        var service = Create(ctx2);

        var result = await service.GetEventByIdAsync(evt.Id, includeStackFrames: false);

        result.Should().NotBeNull();
        result!.StackFrames.Should().BeEmpty();
    }

    // ── GetEventsForIssueAsync ────────────────────────────────────────────────

    [Fact]
    public async Task GetEventsForIssue_NoEvents_ReturnsEmpty()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var service = Create(ctx);

        var (items, totalCount) = await service.GetEventsForIssueAsync(issue.Id, new EventQueryParams());

        items.Should().BeEmpty();
        totalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetEventsForIssue_SortedByTimestampDescending()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        var oldest = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddHours(-2));
        var middle = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddHours(-1));
        var newest = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now);
        var service = Create(ctx);

        var (items, _) = await service.GetEventsForIssueAsync(issue.Id, new EventQueryParams());

        items[0].EventId.Should().Be(newest.EventId);
        items[1].EventId.Should().Be(middle.EventId);
        items[2].EventId.Should().Be(oldest.EventId);
    }

    [Fact]
    public async Task GetEventsForIssue_Paginated_ReturnsCorrectPage()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        for (int i = 0; i < 5; i++)
            await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddMinutes(-i));
        var service = Create(ctx);

        var (page1, total) = await service.GetEventsForIssueAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 2 });
        var (page2, _) = await service.GetEventsForIssueAsync(issue.Id, new EventQueryParams { Page = 2, PageSize = 2 });

        total.Should().Be(5);
        page1.Should().HaveCount(2);
        page2.Should().HaveCount(2);
        page1.Select(e => e.EventId).Should().NotIntersectWith(page2.Select(e => e.EventId));
    }

    [Fact]
    public async Task GetEventsForIssue_TotalCountMatchesAllEvents()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        for (int i = 0; i < 7; i++)
            await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var service = Create(ctx);

        var (_, totalCount) = await service.GetEventsForIssueAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 3 });

        totalCount.Should().Be(7);
    }

    // ── GetEventSummariesAsync ────────────────────────────────────────────────

    [Fact]
    public async Task GetEventSummaries_MapsToDtos()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        for (int i = 0; i < 3; i++)
            await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddMinutes(-i));
        var service = Create(ctx);

        var result = await service.GetEventSummariesAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 10 });

        result.Items.Should().HaveCount(3);
        result.TotalCount.Should().Be(3);
        result.Items.Should().AllSatisfy(s => s.Id.Should().BeGreaterThan(0));
    }

    [Fact]
    public async Task GetEventSummaries_IncludesReleaseName()
    {
        await using var arrange = Ctx();
        var project = await TestHelper.CreateProjectAsync(arrange);
        var issue = await TestHelper.CreateIssueAsync(arrange, project.Id);
        var rawName = $"app@{Guid.NewGuid():N}";
        var release = await TestHelper.CreateReleaseAsync(arrange, project.Id, rawName);
        await TestHelper.CreateEventAsync(arrange, project.Id, issue.Id, releaseId: release.Id);

        // A fresh context: the arranging one already tracks the release and would fill it in
        await using var ctx = Ctx();
        var result = await Create(ctx).GetEventSummariesAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 10 });

        result.Items.Should().ContainSingle().Which.Release.Should().Be(rawName);
    }

    [Fact]
    public async Task GetEventSummaries_TellsTheEventsOfAnIssueApart()
    {
        await using var arrange = Ctx();
        var project = await TestHelper.CreateProjectAsync(arrange);
        var issue = await TestHelper.CreateIssueAsync(arrange, project.Id);
        var evt = await TestHelper.CreateEventAsync(arrange, project.Id, issue.Id);
        await TestHelper.TagEventAsync(arrange, evt.Id, "environment", "staging");
        await TestHelper.TagEventAsync(arrange, evt.Id, "region", "eu");
        evt.RawCompressedJson = System.Text.Encoding.UTF8.GetBytes(
            """{"request":{"method":"POST","url":"https://shop.test/api/orders?page=2"},"contexts":{"browser":{"name":"Firefox","version":"144"}}}""");
        await arrange.SaveChangesAsync();

        await using var ctx = Ctx();
        var result = await Create(ctx).GetEventSummariesAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 10 });

        var traits = result.Items.Should().ContainSingle().Which.Traits;
        traits!.Environment.Should().Be("staging");
        traits.Browser.Should().Be("Firefox 144");
        traits.Request.Should().StartWith("POST ").And.Contain("/api/orders");
    }

    [Fact]
    public async Task GetEventSummaries_DescribesTheDeviceOfAMobileApp()
    {
        await using var arrange = Ctx();
        var project = await TestHelper.CreateProjectAsync(arrange);
        var issue = await TestHelper.CreateIssueAsync(arrange, project.Id);
        var evt = await TestHelper.CreateEventAsync(arrange, project.Id, issue.Id);
        evt.RawCompressedJson = System.Text.Encoding.UTF8.GetBytes(
            """{"transaction":"CheckoutActivity","contexts":{"device":{"name":"Jo's phone","brand":"Google","model":"Pixel 9"},"os":{"name":"Android","version":"16"}}}""");
        await arrange.SaveChangesAsync();

        await using var ctx = Ctx();
        var result = await Create(ctx).GetEventSummariesAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 10 });

        var traits = result.Items.Should().ContainSingle().Which.Traits!;
        traits.Device.Should().Be("Google Pixel 9");
        traits.System.Should().Be("Android 16");
        traits.Transaction.Should().Be("CheckoutActivity");
        traits.Request.Should().BeNull();
        traits.Browser.Should().BeNull();
    }

    [Fact]
    public async Task ProjectSeries_OverTheLast24Hours_HasHourlyBuckets()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var until = new DateTimeOffset(2025, 5, 31, 10, 20, 0, TimeSpan.Zero);

        var series = await Create(ctx).GetProjectEventSeriesAsync(project.Id, new DateRange(until.AddDays(-1), until));

        series.Interval.Should().Be(TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task GetEventSummaries_UnreadablePayload_StillListsTheEvent()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        evt.RawCompressedJson = System.Text.Encoding.UTF8.GetBytes("not json");
        await ctx.SaveChangesAsync();

        var result = await Create(ctx).GetEventSummariesAsync(issue.Id, new EventQueryParams { Page = 1, PageSize = 10 });

        result.Items.Should().ContainSingle().Which.Traits!.Request.Should().BeNull();
    }

    [Fact]
    public async Task GetEventSummaries_Paginated_ReturnsCorrectSlice()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        for (int i = 0; i < 5; i++)
            await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddMinutes(-i));
        var service = Create(ctx);

        var result = await service.GetEventSummariesAsync(issue.Id, new EventQueryParams { Page = 2, PageSize = 2 });

        result.Items.Should().HaveCount(2);
        result.TotalCount.Should().Be(5);
        result.Page.Should().Be(2);
    }

    // ── GetRawEventJsonAsync ──────────────────────────────────────────────────

    [Fact]
    public async Task GetRawEventJson_NotFound_ReturnsNull()
    {
        await using var ctx = Ctx();
        var service = Create(ctx);

        var result = await service.GetRawEventJsonAsync(long.MaxValue);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetRawEventJson_Found_ReturnsDecompressedBytes()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        var compression = StubCompression();
        var service = Create(ctx, compression);
        var parsedEvent = MakeEvent(rawJson: "{\"key\":\"value\"}");
        service.BulkCreateEventsEntities([parsedEvent], project, issue, [], [], []);
        await service.SaveEventsAsync();

        await using var ctx2 = Ctx();
        var service2 = Create(ctx2, compression);
        var evtId = ctx2.Events.First(e => e.EventId == parsedEvent.EventId).Id;

        var result = await service2.GetRawEventJsonAsync(evtId);

        result.Should().NotBeNull();
        System.Text.Encoding.UTF8.GetString(result).Should().Be("{\"key\":\"value\"}");
    }

    // ── GetAdjacentEventIdsAsync ──────────────────────────────────────────────

    [Fact]
    public async Task GetAdjacentEvents_MiddleEvent_ReturnsBothNeighbors()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        var oldest = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddHours(-2));
        var middle = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddHours(-1));
        var newest = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now);
        var service = Create(ctx);

        var result = await service.GetAdjacentEventIdsAsync(issue.Id, middle.Id);

        result.PreviousEventId.Should().Be(oldest.Id);
        result.NextEventId.Should().Be(newest.Id);
    }

    [Fact]
    public async Task GetAdjacentEvents_OldestEvent_NoPrevious()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        var oldest = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddHours(-1));
        await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now);
        var service = Create(ctx);

        var result = await service.GetAdjacentEventIdsAsync(issue.Id, oldest.Id);

        result.PreviousEventId.Should().BeNull();
        result.NextEventId.Should().NotBeNull();
    }

    [Fact]
    public async Task GetAdjacentEvents_NewestEvent_NoNext()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var now = DateTime.UtcNow;
        await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now.AddHours(-1));
        var newest = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: now);
        var service = Create(ctx);

        var result = await service.GetAdjacentEventIdsAsync(issue.Id, newest.Id);

        result.PreviousEventId.Should().NotBeNull();
        result.NextEventId.Should().BeNull();
    }

    [Fact]
    public async Task GetAdjacentEvents_OnlyEvent_BothNull()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var service = Create(ctx);

        var result = await service.GetAdjacentEventIdsAsync(issue.Id, evt.Id);

        result.PreviousEventId.Should().BeNull();
        result.NextEventId.Should().BeNull();
    }

    [Fact]
    public async Task GetAdjacentEvents_SameTimestamp_TieBreaksById()
    {
        // Lines 353/360: compound condition for same-timestamp: (e.Timestamp == currentTimestamp && e.Id > currentEventId)
        // If the || half is removed, tie-breaking by Id wouldn't work when timestamps collide.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var sameTime = new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        // Three events all at the same timestamp — ordering is by Id (auto-increment)
        var first = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: sameTime);
        var middle = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: sameTime);
        var last = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, timestamp: sameTime);

        // Verify IDs are ordered as expected (DB auto-increment)
        first.Id.Should().BeLessThan(middle.Id);
        middle.Id.Should().BeLessThan(last.Id);

        var service = Create(ctx);
        var result = await service.GetAdjacentEventIdsAsync(issue.Id, middle.Id);

        result.PreviousEventId.Should().Be(first.Id, "Id < middle.Id with same timestamp = older");
        result.NextEventId.Should().Be(last.Id, "Id > middle.Id with same timestamp = newer");
    }

    // ── GetMergeGroupEventNavigationAsync ─────────────────────────────────────

    [Fact]
    public async Task GetMergeGroupEventNavigation_MiddleEvent_ReturnsBothNeighbors()
    {
        // Lines 368-388: GetMergeGroupEventNavigationAsync navigates across issues in a merge set.
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue1 = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var issue2 = await TestHelper.CreateIssueAsync(ctx, project.Id);

        // Create a merge set
        var mergeSet = new Domain.Entities.MergeSet
        {
            ProjectId = project.Id, PrimaryIssueId = issue1.Id,
            CreatedAt = DateTime.UtcNow, FirstSeen = DateTime.UtcNow,
            LastSeen = DateTime.UtcNow, OccurrenceCount = 2, Level = Severity.Error,
        };
        ctx.MergeSets.Add(mergeSet);
        await ctx.SaveChangesAsync();
        (await ctx.Issues.FindAsync(issue1.Id))!.MergeSetId = mergeSet.Id;
        (await ctx.Issues.FindAsync(issue2.Id))!.MergeSetId = mergeSet.Id;
        await ctx.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var oldest = await TestHelper.CreateEventAsync(ctx, project.Id, issue1.Id, timestamp: now.AddHours(-2));
        var middle = await TestHelper.CreateEventAsync(ctx, project.Id, issue2.Id, timestamp: now.AddHours(-1));
        var newest = await TestHelper.CreateEventAsync(ctx, project.Id, issue1.Id, timestamp: now);

        var service = Create(ctx);
        var result = await service.GetMergeGroupEventNavigationAsync(mergeSet.Id, middle.Id);

        result.PreviousEventId.Should().Be(oldest.Id);
        result.NextEventId.Should().Be(newest.Id);
    }

    [Fact]
    public async Task GetMergeGroupEventNavigation_OnlyEvent_BothNull()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        var mergeSet = new Domain.Entities.MergeSet
        {
            ProjectId = project.Id, PrimaryIssueId = issue.Id,
            CreatedAt = DateTime.UtcNow, FirstSeen = DateTime.UtcNow,
            LastSeen = DateTime.UtcNow, OccurrenceCount = 1, Level = Severity.Error,
        };
        ctx.MergeSets.Add(mergeSet);
        await ctx.SaveChangesAsync();
        (await ctx.Issues.FindAsync(issue.Id))!.MergeSetId = mergeSet.Id;
        await ctx.SaveChangesAsync();

        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);
        var service = Create(ctx);

        var result = await service.GetMergeGroupEventNavigationAsync(mergeSet.Id, evt.Id);

        result.PreviousEventId.Should().BeNull();
        result.NextEventId.Should().BeNull();
    }
}
