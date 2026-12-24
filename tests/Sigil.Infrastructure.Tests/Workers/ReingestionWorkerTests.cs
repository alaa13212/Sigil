using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Domain.Interfaces;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Workers;

/// <summary>Events are parsed to the fingerprint that <see cref="_fingerprints"/> holds for them.</summary>
[Collection(DbCollection)]
public class ReingestionWorkerTests(TestDatabaseFixture fixture)
{
    private readonly Dictionary<string, string> _fingerprints = [];
    private readonly HashSet<string> _filtered = [];

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static string NewFingerprint() => Guid.NewGuid().ToString("N");

    private async Task<(Project Project, Issue First, Issue Second)> TwoIssuesAsync(SigilDbContext ctx)
    {
        var project = await TestHelper.CreateProjectAsync(ctx);
        return (project, await TestHelper.CreateIssueAsync(ctx, project.Id), await TestHelper.CreateIssueAsync(ctx, project.Id));
    }

    private async Task<CapturedEvent> EventAsync(SigilDbContext ctx, Issue issue, string fingerprint)
    {
        var evt = await TestHelper.CreateEventAsync(ctx, issue.ProjectId, issue.Id);
        evt.RawCompressedJson = System.Text.Encoding.UTF8.GetBytes(evt.EventId);
        await ctx.Database.ExecuteSqlAsync($"""UPDATE "Events" SET "RawCompressedJson" = {evt.RawCompressedJson} WHERE "Id" = {evt.Id}""");
        _fingerprints[evt.EventId] = fingerprint;
        return evt;
    }

    private async Task<ReingestionJob> RunAsync(int projectId, int? issueId = null)
    {
        await using var ctx = Ctx();
        var job = new ReingestionJob { ProjectId = projectId, IssueId = issueId, CreatedAt = DateTime.UtcNow };
        ctx.ReingestionJobs.Add(job);
        await ctx.SaveChangesAsync();

        var now = Substitute.For<IDateTime>();
        now.UtcNow.Returns(_ => DateTime.UtcNow);

        var compression = Substitute.For<ICompressionService>();
        compression.DecompressToString(Arg.Any<byte[]>()).Returns(c => System.Text.Encoding.UTF8.GetString(c.Arg<byte[]>()));

        var parser = Substitute.For<IEventParser>();
        parser.Parse(Arg.Any<EventParsingContext>(), Arg.Any<string>(), Arg.Any<DateTime>()).Returns(c =>
        {
            var eventId = c.Arg<string>().Split('\n')[^1];
            return Task.FromResult<List<ParsedEvent>>(
            [
                new ParsedEvent
                {
                    EventId = eventId, Timestamp = DateTime.UtcNow, Platform = Platform.CSharp, Level = Severity.Error, RawJson = "{}",
                    NormalizedMessage = "title of " + _fingerprints[eventId], Fingerprint = _fingerprints[eventId],
                },
            ]);
        });

        var contextBuilder = Substitute.For<IEventParsingContextBuilder>();
        contextBuilder.BuildAsync(projectId).Returns(new EventParsingContext
        {
            ProjectId = projectId, NormalizationRules = [], AutoTagRules = [], StackTraceFilters = [],
            InboundFilters = [new EventFilter { ProjectId = projectId, Field = "message", Value = "x" }],
        });
        var filters = Substitute.For<IEventFilterEngine>();
        filters.ShouldRejectEvent(Arg.Any<ParsedEvent>(), Arg.Any<List<EventFilter>>())
            .Returns(c => _filtered.Contains(c.Arg<ParsedEvent>().EventId));

        var services = new ServiceCollection();
        services.AddScoped(_ => Ctx());
        services.AddSingleton(now);
        services.AddSingleton(compression);
        services.AddSingleton(parser);
        services.AddSingleton(contextBuilder);
        services.AddSingleton(filters);
        services.AddSingleton(Substitute.For<IIssueCache>());
        services.AddSingleton(Substitute.For<IEventFilterService>());
        services.AddSingleton<IEventRanker, EventRanker>();
        services.AddScoped<IIssueActivityLogger, IssueActivityService>();
        services.AddScoped<IIssueIngestionService, IssueService>();
        services.AddScoped<IMergeSetAggregator, MergeSetService>();
        services.AddScoped<IssueFolder>();
        services.AddScoped(sp =>
        {
            var access = Substitute.For<IProjectEntityAccess>();
            access.GetProjectByIdAsync(projectId).Returns(_ => sp.GetRequiredService<SigilDbContext>().Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId));
            return access;
        });

        await using var provider = services.BuildServiceProvider();
        var worker = new ReingestionWorker(provider, NullLogger<ReingestionWorker>.Instance);
        var process = typeof(ReingestionWorker).GetMethod("ProcessJobAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)process.Invoke(worker, [job.Id, CancellationToken.None])!;

        await using var verify = Ctx();
        return await verify.ReingestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id);
    }

    [Fact]
    public async Task Regrouping_KeepsTheIssueWhenOnlyItsFingerprintChanged()
    {
        await using var ctx = Ctx();
        var (project, issue, _) = await TwoIssuesAsync(ctx);
        await ctx.Issues.Where(i => i.Id == issue.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, IssueStatus.Resolved));
        var fingerprint = NewFingerprint();
        await EventAsync(ctx, issue, fingerprint);
        await EventAsync(ctx, issue, fingerprint);

        var job = await RunAsync(project.Id);

        job.Status.Should().Be(ReingestionJobStatus.Completed, job.Error);
        job.MovedEvents.Should().Be(0);
        await using var verify = Ctx();
        var kept = await verify.Issues.SingleAsync(i => i.Id == issue.Id);
        kept.Fingerprint.Should().Be(fingerprint);
        kept.Title.Should().Be("title of " + fingerprint);
        kept.Status.Should().Be(IssueStatus.Resolved);
        kept.OccurrenceCount.Should().Be(2);
    }

    [Fact]
    public async Task Regrouping_CombinesDuplicatesAndKeepsTheirTriage()
    {
        await using var ctx = Ctx();
        var (project, first, second) = await TwoIssuesAsync(ctx);
        var user = await TestHelper.CreateUserAsync(ctx);
        var viewer = await TestHelper.CreateUserAsync(ctx);
        var fingerprint = NewFingerprint();
        await EventAsync(ctx, first, fingerprint);
        await EventAsync(ctx, second, fingerprint);

        await ctx.Issues.Where(i => i.Id == first.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, IssueStatus.Resolved).SetProperty(i => i.ResolvedAt, DateTime.UtcNow));
        await ctx.Issues.Where(i => i.Id == second.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Priority, Priority.High).SetProperty(i => i.AssignedToId, user.Id));
        ctx.IssueActivities.Add(new IssueActivity { IssueId = second.Id, Action = IssueActivityAction.Commented, Message = "keep me", Timestamp = DateTime.UtcNow });
        ctx.UserIssueStates.AddRange(
            new UserIssueState { UserId = user.Id, IssueId = first.Id },
            new UserIssueState { UserId = user.Id, IssueId = second.Id, IsBookmarked = true, BookmarkedAt = DateTime.UtcNow },
            new UserIssueState { UserId = viewer.Id, IssueId = second.Id, IsBookmarked = true });
        ctx.SharedIssueLinks.Add(new SharedIssueLink { Token = Guid.NewGuid(), IssueId = second.Id, CreatedByUserId = user.Id, ExpiresAt = DateTime.UtcNow.AddDays(1) });
        ctx.ExternalIssueLinks.AddRange(
            new ExternalIssueLink { IssueId = first.Id, ExternalId = "1", ExternalUrl = "https://tracker.test/1" },
            new ExternalIssueLink { IssueId = second.Id, ExternalId = "2", ExternalUrl = "https://tracker.test/2" });
        await ctx.SaveChangesAsync();

        var job = await RunAsync(project.Id);

        job.Status.Should().Be(ReingestionJobStatus.Completed, job.Error);
        await using var verify = Ctx();
        var left = await verify.Issues.SingleAsync(i => i.ProjectId == project.Id);
        left.Id.Should().Be(first.Id);
        left.OccurrenceCount.Should().Be(2);
        left.Status.Should().Be(IssueStatus.Open, "one of the two was still open");
        left.ResolvedAt.Should().BeNull();
        left.Priority.Should().Be(Priority.High);
        left.AssignedToId.Should().Be(user.Id);

        var activities = await verify.IssueActivities.Where(a => a.IssueId == first.Id).ToListAsync();
        activities.Should().Contain(a => a.Message == "keep me");
        activities.Should().ContainSingle(a => a.Action == IssueActivityAction.Merged)
            .Which.Message.Should().Contain($"#{second.Id}").And.Contain("https://tracker.test/2");
        (await verify.UserIssueStates.Where(s => s.IssueId == first.Id && s.IsBookmarked).Select(s => s.UserId).ToListAsync())
            .Should().BeEquivalentTo([user.Id, viewer.Id]);
        (await verify.SharedIssueLinks.CountAsync(l => l.IssueId == first.Id)).Should().Be(1);
        (await verify.ExternalIssueLinks.SingleAsync(l => l.IssueId == first.Id)).ExternalId.Should().Be("1");
    }

    [Fact]
    public async Task Regrouping_DissolvesAGroupThatIsNowOneIssue()
    {
        await using var ctx = Ctx();
        var (project, first, second) = await TwoIssuesAsync(ctx);
        var fingerprint = NewFingerprint();
        await EventAsync(ctx, first, fingerprint);
        await EventAsync(ctx, second, fingerprint);
        await GroupAsync(ctx, second, first, second);

        var job = await RunAsync(project.Id);

        job.Status.Should().Be(ReingestionJobStatus.Completed, job.Error);
        await using var verify = Ctx();
        (await verify.Issues.SingleAsync(i => i.ProjectId == project.Id)).MergeSetId.Should().BeNull();
        (await verify.MergeSets.AnyAsync(m => m.ProjectId == project.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Regrouping_SplitsAnIssueWhoseEventsNowDiffer()
    {
        await using var ctx = Ctx();
        var (project, issue, _) = await TwoIssuesAsync(ctx);
        var other = NewFingerprint();
        await EventAsync(ctx, issue, issue.Fingerprint);
        var moved = await EventAsync(ctx, issue, other);

        var job = await RunAsync(project.Id);

        job.Status.Should().Be(ReingestionJobStatus.Completed, job.Error);
        job.MovedEvents.Should().Be(1);
        await using var verify = Ctx();
        var created = await verify.Issues.SingleAsync(i => i.ProjectId == project.Id && i.Fingerprint == other);
        (await verify.Events.SingleAsync(e => e.Id == moved.Id)).IssueId.Should().Be(created.Id);
        (await verify.Issues.SingleAsync(i => i.Id == issue.Id)).Fingerprint.Should().Be(issue.Fingerprint);
    }

    [Fact]
    public async Task Regrouping_AcrossBatches_KeepsOneIssue()
    {
        await using var ctx = Ctx();
        var (project, first, second) = await TwoIssuesAsync(ctx);
        var fingerprint = NewFingerprint();
        for (var i = 0; i < 260; i++)
        {
            await EventAsync(ctx, first, fingerprint);
            await EventAsync(ctx, second, fingerprint);
        }

        var job = await RunAsync(project.Id);

        job.Status.Should().Be(ReingestionJobStatus.Completed, job.Error);
        await using var verify = Ctx();
        var left = await verify.Issues.SingleAsync(i => i.ProjectId == project.Id);
        left.Id.Should().Be(first.Id);
        left.OccurrenceCount.Should().Be(520);
    }

    [Fact]
    public async Task Filtering_AllEventsOfAPrimaryIssue_LeavesItsGroupIntact()
    {
        await using var ctx = Ctx();
        var (project, first, second) = await TwoIssuesAsync(ctx);
        var third = await TestHelper.CreateIssueAsync(ctx, project.Id);
        _filtered.Add((await EventAsync(ctx, first, first.Fingerprint)).EventId);
        await EventAsync(ctx, second, second.Fingerprint);
        await EventAsync(ctx, third, third.Fingerprint);
        await GroupAsync(ctx, first, first, second, third);

        var job = await RunAsync(project.Id);

        job.Status.Should().Be(ReingestionJobStatus.Completed, job.Error);
        await using var verify = Ctx();
        (await verify.Issues.AnyAsync(i => i.Id == first.Id)).Should().BeFalse();
        var group = await verify.MergeSets.SingleAsync(m => m.ProjectId == project.Id);
        group.PrimaryIssueId.Should().Be(second.Id);
        group.OccurrenceCount.Should().Be(2);
    }

    private static async Task GroupAsync(SigilDbContext ctx, Issue primary, params Issue[] issues)
    {
        var group = new MergeSet { ProjectId = primary.ProjectId, PrimaryIssueId = primary.Id, CreatedAt = DateTime.UtcNow };
        ctx.MergeSets.Add(group);
        await ctx.SaveChangesAsync();
        var ids = issues.Select(i => i.Id).ToList();
        await ctx.Issues.Where(i => ids.Contains(i.Id)).ExecuteUpdateAsync(s => s.SetProperty(i => i.MergeSetId, group.Id));
    }
}
