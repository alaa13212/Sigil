using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Workers;

[Collection(DbCollection)]
public class IssueTrackerSyncWorkerTests(TestDatabaseFixture fixture)
{
    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    // Share one provider per test so all encrypt/decrypt calls within a test use the same key
    private readonly EphemeralDataProtectionProvider _dpProvider = new();

    private readonly IIssueCache _issueCache = Substitute.For<IIssueCache>();

    private TokenEncryptionService CreateEncryption() => new(_dpProvider);

    private static Task InvokeSyncAllAsync(IssueTrackerSyncWorker worker)
    {
        var mi = typeof(IssueTrackerSyncWorker)
            .GetMethod("SyncAllAsync", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException(nameof(IssueTrackerSyncWorker), "SyncAllAsync");
        return (Task)mi.Invoke(worker, [CancellationToken.None])!;
    }

    private IssueTrackerSyncWorker CreateWorker(IIssueTrackerClient? mockClient = null)
    {
        var clients = mockClient != null
            ? (IEnumerable<IIssueTrackerClient>)[mockClient]
            : [];
        var services = new ServiceCollection();
        services.AddScoped(_ => Ctx());
        services.AddScoped(_ => CreateEncryption());
        services.AddSingleton(clients);
        services.AddSingleton(_issueCache);
        var sp = services.BuildServiceProvider();

        var dt = Substitute.For<IDateTime>();
        dt.UtcNow.Returns(new DateTime(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc));
        return new IssueTrackerSyncWorker(sp, dt, NullLogger<IssueTrackerSyncWorker>.Instance);
    }

    private async Task<IssueTrackerConfig> CreateConfigAsync(
        SigilDbContext ctx,
        int projectId,
        TrackerType type = TrackerType.GitHub,
        bool twoWaySync = true,
        bool enabled = true)
    {
        var config = new IssueTrackerConfig
        {
            ProjectId = projectId,
            TrackerType = type,
            EncryptedConfig = CreateEncryption().Encrypt("""{"owner":"acme","repo":"app","pat":"tok"}"""),
            Enabled = enabled,
            TwoWaySync = twoWaySync,
            CreatedAt = DateTime.UtcNow,
        };
        ctx.IssueTrackerConfigs.Add(config);
        await ctx.SaveChangesAsync();
        return config;
    }

    private static async Task<ExternalIssueLink> CreateLinkAsync(
        SigilDbContext ctx,
        int issueId,
        TrackerType type = TrackerType.GitHub,
        string externalId = "42",
        string externalStatus = "open")
    {
        var link = new ExternalIssueLink
        {
            IssueId = issueId,
            TrackerType = type,
            ExternalId = externalId,
            ExternalUrl = "https://github.com/acme/app/issues/42",
            ExternalStatus = externalStatus,
            CreatedAt = DateTime.UtcNow,
        };
        ctx.ExternalIssueLinks.Add(link);
        await ctx.SaveChangesAsync();
        return link;
    }

    private static IIssueTrackerClient MockClient(
        string statusString,
        bool isCompleted,
        TrackerType type = TrackerType.GitHub)
    {
        var client = Substitute.For<IIssueTrackerClient>();
        client.TrackerType.Returns(type);
        client.GetStatusAsync(Arg.Any<TrackerConfig>(), Arg.Any<string>())
            .Returns(new ExternalIssueStatus("42", statusString, isCompleted));
        client.CloseIssueAsync(Arg.Any<TrackerConfig>(), Arg.Any<string>())
            .Returns(true);
        return client;
    }

    // ── Issues that came back ─────────────────────────────────────────────────

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 0)] // came back before the last sync
    [InlineData(true, false, 0)] // one-way sync leaves tickets alone
    public async Task SyncAll_IssueCameBack_OpensItsClosedTicket(bool sinceLastSync, bool twoWaySync, int opened)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var lastSync = new DateTime(2026, 4, 1, 11, 0, 0, DateTimeKind.Utc);
        // The event arrived before the last sync, but may have waited in the queue
        issue.CameBackAt = lastSync.AddMinutes(-2);
        ctx.IssueActivities.Add(new IssueActivity { IssueId = issue.Id, Action = IssueActivityAction.Unresolved, Timestamp = lastSync.AddMinutes(sinceLastSync ? 1 : -1) });
        await ctx.SaveChangesAsync();
        await CreateConfigAsync(ctx, project.Id, twoWaySync: twoWaySync);
        var ticket = Guid.NewGuid().ToString("N");
        var link = await CreateLinkAsync(ctx, issue.Id, externalId: ticket, externalStatus: "closed");
        link.LastSyncedAt = lastSync;
        await ctx.SaveChangesAsync();
        var client = MockClient("closed", isCompleted: true);
        client.ReopenIssueAsync(Arg.Any<TrackerConfig>(), ticket).Returns(_ =>
        {
            client.GetStatusAsync(Arg.Any<TrackerConfig>(), ticket).Returns(new ExternalIssueStatus(ticket, "open", false));
            return true;
        });

        await InvokeSyncAllAsync(CreateWorker(client));

        await client.Received(opened).ReopenIssueAsync(Arg.Any<TrackerConfig>(), ticket);
        await using var verify = Ctx();
        verify.Issues.Single(i => i.Id == issue.Id).Status.Should().Be(IssueStatus.Open);
        verify.ExternalIssueLinks.Single(l => l.Id == link.Id).ExternalStatus.Should().Be(opened == 1 ? "open" : "closed");
    }

    // ── Ignored issues ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task SyncAll_IgnoredIssue_ClosesTheTicketOnlyWhenItIsIgnoredForGood(bool untilLater, int closed)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Ignored;
        issue.IgnoredUntilEvents = untilLater ? 100 : null;
        await ctx.SaveChangesAsync();
        await CreateConfigAsync(ctx, project.Id);
        var ticket = Guid.NewGuid().ToString("N");
        await CreateLinkAsync(ctx, issue.Id, externalId: ticket);
        var client = MockClient("open", isCompleted: false);

        await InvokeSyncAllAsync(CreateWorker(client));

        await client.Received(closed).CloseIssueAsync(Arg.Any<TrackerConfig>(), ticket);
        await using var verify = Ctx();
        verify.Issues.Single(i => i.Id == issue.Id).Status.Should().Be(IssueStatus.Ignored);
    }

    [Fact]
    public async Task SyncAll_TicketClosedWhileIgnoredForNow_ResolvesTheIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Ignored;
        issue.IgnoredAt = DateTime.UtcNow;
        issue.IgnoredUntilEvents = 100;
        await ctx.SaveChangesAsync();
        await CreateConfigAsync(ctx, project.Id);
        await CreateLinkAsync(ctx, issue.Id, externalStatus: "open");

        await InvokeSyncAllAsync(CreateWorker(MockClient("closed", isCompleted: true)));

        await using var verify = Ctx();
        var updated = verify.Issues.Single(i => i.Id == issue.Id);
        updated.Status.Should().Be(IssueStatus.Resolved);
        updated.IgnoredAt.Should().BeNull();
        updated.IgnoredUntilEvents.Should().BeNull();
        _issueCache.Received().InvalidateAll();
    }

    // ── External closed → Sigil issue resolved ────────────────────────────────

    [Fact]
    public async Task SyncAll_ExternalClosed_ResolvesSigilIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Open;
        await ctx.SaveChangesAsync();

        await CreateConfigAsync(ctx, project.Id, twoWaySync: true);
        await CreateLinkAsync(ctx, issue.Id, externalStatus: "open");

        // External is now "closed" / completed
        var client = MockClient("closed", isCompleted: true);
        var worker = CreateWorker(client);

        await InvokeSyncAllAsync(worker);

        await using var verify = Ctx();
        var updated = verify.Issues.First(i => i.Id == issue.Id);
        updated.Status.Should().Be(IssueStatus.Resolved);

        var link = verify.ExternalIssueLinks.First(l => l.IssueId == issue.Id);
        link.ExternalStatus.Should().Be("closed");
        link.LastSyncedAt.Should().Be(new DateTime(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc));
    }

    // ── Sigil resolved → external issue closed ───────────────────────────────

    [Fact]
    public async Task SyncAll_SigilResolved_ClosesExternalIssue()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Resolved;
        await ctx.SaveChangesAsync();

        await CreateConfigAsync(ctx, project.Id, twoWaySync: true);
        await CreateLinkAsync(ctx, issue.Id, externalStatus: "open");

        // External is still open; first call returns open, after close returns closed
        var client = Substitute.For<IIssueTrackerClient>();
        client.TrackerType.Returns(TrackerType.GitHub);
        client.GetStatusAsync(Arg.Any<TrackerConfig>(), Arg.Any<string>())
            .Returns(
                new ExternalIssueStatus("42", "open", false),    // first call: still open
                new ExternalIssueStatus("42", "closed", true));  // second call: after close
        client.CloseIssueAsync(Arg.Any<TrackerConfig>(), Arg.Any<string>()).Returns(true);

        var worker = CreateWorker(client);
        await InvokeSyncAllAsync(worker);

        await client.Received(1).CloseIssueAsync(Arg.Any<TrackerConfig>(), "42");

        await using var verify = Ctx();
        var link = verify.ExternalIssueLinks.First(l => l.IssueId == issue.Id);
        link.ExternalStatus.Should().Be("closed");
    }

    // ── No two-way sync → only the shown status is refreshed ─────────────────

    [Fact]
    public async Task SyncAll_TwoWaySyncDisabled_RefreshesTheStatusAndLeavesTheIssueAlone()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await CreateConfigAsync(ctx, project.Id, twoWaySync: false);
        await CreateLinkAsync(ctx, issue.Id, externalStatus: "open");
        var client = MockClient("closed", isCompleted: true);

        await InvokeSyncAllAsync(CreateWorker(client));

        await using var verify = Ctx();
        verify.ExternalIssueLinks.First(l => l.IssueId == issue.Id).ExternalStatus.Should().Be("closed");
        verify.Issues.First(i => i.Id == issue.Id).Status.Should().Be(IssueStatus.Open);
    }

    [Fact]
    public async Task SyncAll_TwoWaySyncDisabled_LeavesTheTicketOfAResolvedIssueAlone()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Resolved;
        await ctx.SaveChangesAsync();
        await CreateConfigAsync(ctx, project.Id, twoWaySync: false);
        await CreateLinkAsync(ctx, issue.Id, externalId: "untouched");
        var client = MockClient("open", isCompleted: false);

        await InvokeSyncAllAsync(CreateWorker(client));

        await client.DidNotReceive().GetStatusAsync(Arg.Any<TrackerConfig>(), "untouched");
        await client.DidNotReceive().CloseIssueAsync(Arg.Any<TrackerConfig>(), "untouched");
    }

    // ── Config disabled → links not synced ───────────────────────────────────

    [Fact]
    public async Task SyncAll_ConfigDisabled_SkipsLinks()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        await CreateConfigAsync(ctx, project.Id, twoWaySync: true, enabled: false);
        await CreateLinkAsync(ctx, issue.Id);

        var client = Substitute.For<IIssueTrackerClient>();
        client.TrackerType.Returns(TrackerType.GitHub);

        var worker = CreateWorker(client);
        await InvokeSyncAllAsync(worker);

        await client.DidNotReceive().GetStatusAsync(Arg.Any<TrackerConfig>(), Arg.Any<string>());
    }

    // ── External still open, Sigil open → no change ──────────────────────────

    [Fact]
    public async Task SyncAll_ExternalOpen_SigilOpen_NoChange()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Open;
        await ctx.SaveChangesAsync();

        await CreateConfigAsync(ctx, project.Id, twoWaySync: true);
        await CreateLinkAsync(ctx, issue.Id, externalStatus: "open");

        var client = MockClient("open", isCompleted: false);
        var worker = CreateWorker(client);
        await InvokeSyncAllAsync(worker);

        await using var verify = Ctx();
        var updated = verify.Issues.First(i => i.Id == issue.Id);
        updated.Status.Should().Be(IssueStatus.Open, "no sync direction triggered");
    }

    // ── LastSyncedAt is stamped ───────────────────────────────────────────────

    [Fact]
    public async Task SyncAll_AlwaysStampsLastSyncedAt()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);

        await CreateConfigAsync(ctx, project.Id, twoWaySync: true);
        await CreateLinkAsync(ctx, issue.Id, externalStatus: "open");

        var client = MockClient("open", isCompleted: false);
        var worker = CreateWorker(client);
        await InvokeSyncAllAsync(worker);

        await using var verify = Ctx();
        var link = verify.ExternalIssueLinks.First(l => l.IssueId == issue.Id);
        link.LastSyncedAt.Should().Be(new DateTime(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task SyncAll_KeepsWhatHappensToTheIssueInTheMeantime()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await CreateConfigAsync(ctx, project.Id);
        string ticket = Guid.NewGuid().ToString("N");
        await CreateLinkAsync(ctx, issue.Id, externalId: ticket);
        var client = MockClient("open", isCompleted: false);
        client.GetStatusAsync(Arg.Any<TrackerConfig>(), ticket).Returns(_ =>
        {
            using var other = Ctx();
            other.Issues.Where(i => i.Id == issue.Id).ExecuteUpdate(s => s.SetProperty(i => i.OccurrenceCount, 77));
            return new ExternalIssueStatus(ticket, "in progress", false);
        });

        await InvokeSyncAllAsync(CreateWorker(client));

        await using var verify = Ctx();
        verify.Issues.Single(i => i.Id == issue.Id).OccurrenceCount.Should().Be(77);
        verify.ExternalIssueLinks.Single(l => l.IssueId == issue.Id).ExternalStatus.Should().Be("in progress");
    }
}
