using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Storage;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public sealed class AttachmentServiceTests(TestDatabaseFixture fixture) : IDisposable
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("sigil-files-").FullName;
    private long _maxTotal = 1000;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private AttachmentService Service(SigilDbContext ctx, DateTime? now = null)
    {
        var limits = Substitute.For<IAttachmentLimits>();
        limits.MaxTotalBytes(Arg.Any<int>()).Returns(_ => _maxTotal);
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(now ?? Now);
        return new AttachmentService(ctx, new LocalFileStorage(Options.Create(new FileStorageOptions { Path = _directory })), limits, clock, NullLogger<AttachmentService>.Instance);
    }

    private static AttachmentUpload Upload(string eventId, string name = "log.txt", string content = "hello") =>
        new(eventId, name, "text/plain", AttachmentKind.File, Encoding.UTF8.GetBytes(content));

    private async Task<(int ProjectId, CapturedEvent Event)> ArrangeAsync()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        return (project.Id, await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, Now));
    }

    private int FileCount => Directory.GetFiles(_directory, "*", SearchOption.AllDirectories).Length;

    [Fact]
    public async Task AFile_IsFoundThroughItsEventOnly()
    {
        var (projectId, evt) = await ArrangeAsync();
        var (_, other) = await ArrangeAsync();
        await using var ctx = Ctx();
        var service = Service(ctx);

        await service.StoreAsync(projectId, Upload(evt.EventId), Now);
        await service.StoreAsync(projectId, Upload(evt.EventId), Now.AddMinutes(1));

        var attachment = (await service.GetAttachmentsAsync(evt.Id)).Should().ContainSingle("the same envelope can arrive twice").Subject;
        attachment.Name.Should().Be("log.txt");
        var content = await service.OpenAsync(evt.Id, attachment.Id);
        using (var reader = new StreamReader(content!.Content)) (await reader.ReadToEndAsync()).Should().Be("hello");
        (await service.OpenAsync(other.Id, attachment.Id)).Should().BeNull();
        (await service.GetAttachmentsAsync(other.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task AFileSentToAnotherProject_IsNotShownOnTheEvent()
    {
        var (_, evt) = await ArrangeAsync();
        var (otherProjectId, _) = await ArrangeAsync();
        await using var ctx = Ctx();
        var service = Service(ctx);

        await service.StoreAsync(otherProjectId, Upload(evt.EventId), Now);

        (await service.GetAttachmentsAsync(evt.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task AFullProject_LosesItsOldestFiles()
    {
        var (projectId, evt) = await ArrangeAsync();
        await using var ctx = Ctx();
        var service = Service(ctx);
        _maxTotal = 25;

        for (var i = 0; i < 4; i++)
            await service.StoreAsync(projectId, Upload(evt.EventId, $"{i}.txt", "0123456789"), Now.AddMinutes(i));

        (await service.GetAttachmentsAsync(evt.Id)).Select(a => a.Name).Should().Equal("2.txt", "3.txt");
        FileCount.Should().Be(2);
    }

    [Fact]
    public async Task Orphans_AreDeletedWithTheirFiles_UnlessTheirEventMayStillCome()
    {
        var (projectId, evt) = await ArrangeAsync();
        await using var ctx = Ctx();
        var service = Service(ctx);
        await service.StoreAsync(projectId, Upload(evt.EventId, "kept.txt"), Now);
        await service.StoreAsync(projectId, Upload("gone"), Now);
        await service.StoreAsync(projectId, Upload("failed"), Now.AddSeconds(1));
        await service.StoreAsync(projectId, Upload("new"), Now.AddDays(2));
        ctx.RawEnvelopes.Add(new RawEnvelope { ProjectId = projectId, RawData = "{}", ReceivedAt = Now.AddSeconds(1), Error = "x" });
        await ctx.SaveChangesAsync();

        await Service(ctx, Now.AddDays(2)).DeleteOrphansAsync();

        (await ctx.EventAttachments.Where(a => a.ProjectId == projectId).Select(a => a.EventId).ToListAsync())
            .Should().BeEquivalentTo([evt.EventId, "failed", "new"]);
        FileCount.Should().Be(3);

        await ctx.Projects.Where(p => p.Id == projectId).ExecuteDeleteAsync();
        await Service(ctx, Now.AddDays(9)).DeleteOrphansAsync();
        FileCount.Should().Be(0, "the files of a deleted project go too");
    }

    [Fact]
    public async Task LocalStorage_StaysInItsDirectory()
    {
        var storage = new LocalFileStorage(Options.Create(new FileStorageOptions { Path = _directory }));

        await FluentActions.Awaiting(() => storage.OpenAsync("../secret")).Should().ThrowAsync<ArgumentException>();
        (await storage.OpenAsync("a/missing")).Should().BeNull();
        await storage.DeleteAsync("a/missing");
    }
}
