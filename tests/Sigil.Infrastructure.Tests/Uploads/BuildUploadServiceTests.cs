using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Storage;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Uploads;

namespace Sigil.Infrastructure.Tests.Uploads;

[Collection(DbCollection)]
public sealed class BuildUploadServiceTests(TestDatabaseFixture fixture) : IDisposable
{
    private const string Map = """{"version":3,"sources":["../src/app.ts"],"names":[],"mappings":"AAAA"}""";

    private readonly string _directory = Directory.CreateTempSubdirectory("sigil-uploads-").FullName;
    private DateTime _now = new(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(_directory, true);

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private IDateTime Clock()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(_ => _now);
        return clock;
    }

    private ChunkStore Chunks(SigilDbContext ctx) => new(ctx, new LocalFileStorage(Options.Create(new FileStorageOptions { Path = _directory })), Clock());

    private BuildUploadService Service(SigilDbContext ctx)
    {
        var releases = new ReleaseService(ctx, Substitute.For<IReleaseCache>());
        return new BuildUploadService(Chunks(ctx), new SourceMapService(ctx, new GzipCompressionService(), Clock(), releases), releases, Clock());
    }

    private static string Sha1(byte[] content) => Convert.ToHexStringLower(SHA1.HashData(content));

    /// <summary>An archive with the eight bytes that sentry-cli writes before the zip file.</summary>
    private static byte[] Bundle(string manifest, params (string Path, string Content)[] files)
    {
        using var zip = new MemoryStream();
        zip.Write([.. "SYSB"u8, 2, 0, 0, 0]);
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            foreach (var (path, content) in files.Append(("manifest.json", manifest)))
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(content);
            }
        }

        return zip.ToArray();
    }

    private static string Manifest(string? debugId) =>
        $$$"""
        {"files":{
          "_/_/app.js":{"type":"minified_source","url":"~/js/app.js","headers":{{{{(debugId is null ? "" : $"\"debug-id\":\"{debugId}\",")}}}"sourcemap":"app.js.map"}},
          "_/_/app.js.map":{"type":"source_map","url":"~/js/app.js.map","headers":{ } }
        } }
        """;

    private static async Task<AssembleResult> UploadAsync(BuildUploadService service, int projectId, byte[] file, string? release, int chunkSize = 100)
    {
        var chunks = file.Chunk(chunkSize).ToList();
        foreach (var chunk in chunks)
            (await service.SaveChunkAsync(projectId, Sha1(chunk), new MemoryStream(chunk))).Should().BeTrue();
        return await service.AssembleSourceMapsAsync(projectId, new AssembleRequest(Sha1(file), [.. chunks.Select(Sha1)]), release);
    }

    [Fact]
    public async Task Bundle_IsStoredForItsReleaseAndDebugId()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var debugId = Guid.NewGuid();
        var bundle = Bundle(Manifest(debugId.ToString()), ("_/_/app.js", "a()"), ("_/_/app.js.map", Map));

        (await UploadAsync(Service(ctx), project.Id, bundle, "shop@2.0.0")).Should().BeEquivalentTo(AssembleResult.Done);
        (await UploadAsync(Service(ctx), project.Id, bundle, "shop@2.0.0")).State.Should().Be(AssembleState.Done);

        await using var check = Ctx();
        var map = await check.SourceMaps.Include(s => s.Release).SingleAsync(s => s.ProjectId == project.Id);
        map.DebugId.Should().Be(debugId);
        map.MinifiedFilePath.Should().Be("~/js/app.js");
        map.Release!.RawName.Should().Be("shop@2.0.0");
        map.Release.SemanticVersion.Should().Be("2.0.0");
        map.Release.AwaitsFirstEvent.Should().BeTrue();
    }

    [Fact]
    public async Task Bundle_WithoutDebugIdOrRelease_StoresNothing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        await UploadAsync(Service(ctx), project.Id, Bundle(Manifest(null), ("_/_/app.js", "a()"), ("_/_/app.js.map", Map)), null);

        (await ctx.SourceMaps.AnyAsync(s => s.ProjectId == project.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Bundle_WithoutDebugIds_ReplacesTheMapsOfTheRelease()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        foreach (string source in new[] { "a.ts", "b.ts" })
            await UploadAsync(Service(ctx), project.Id, Bundle(Manifest(null), ("_/_/app.js", "a()"), ("_/_/app.js.map", Map.Replace("app.ts", source))), "shop@1");

        await using var check = Ctx();
        var map = await check.SourceMaps.SingleAsync(s => s.ProjectId == project.Id);
        new GzipCompressionService().DecompressToString(map.CompressedMapData).Should().Contain("b.ts");
    }

    [Fact]
    public async Task Assemble_TellsWhichChunksAreMissing()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var other = await TestHelper.CreateProjectAsync(ctx);
        byte[] first = [1, 2], second = [3, 4];
        await Service(ctx).SaveChunkAsync(project.Id, Sha1(first), new MemoryStream(first));
        await Service(ctx).SaveChunkAsync(other.Id, Sha1(second), new MemoryStream(second));

        var result = await Service(ctx).AssembleSourceMapsAsync(project.Id, new AssembleRequest(Sha1([1, 2, 3, 4]), [Sha1(first), Sha1(second)]), null);

        result.Should().BeEquivalentTo(new AssembleResult(AssembleState.MissingChunks, [Sha1(second)]));
    }

    [Theory]
    [InlineData("not a zip file", "not a readable zip archive")]
    [InlineData(null, "not valid JSON")]
    public async Task Assemble_SaysWhyAFileCannotBeUsed(string? file, string problem)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var content = file is null ? Bundle(Manifest(null), ("_/_/app.js", "a()"), ("_/_/app.js.map", "{")) : Encoding.UTF8.GetBytes(file);

        var result = await UploadAsync(Service(ctx), project.Id, content, "shop@1");

        result.State.Should().Be(AssembleState.Failed);
        result.Problem.Should().NotBeNullOrEmpty().And.Contain(problem);
    }

    [Fact]
    public async Task Assemble_RefusesAWrongChecksum()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        byte[] chunk = [1, 2];
        await Service(ctx).SaveChunkAsync(project.Id, Sha1(chunk), new MemoryStream(chunk));

        (await Service(ctx).AssembleSourceMapsAsync(project.Id, new AssembleRequest(Sha1([9]), [Sha1(chunk)]), null)).State.Should().Be(AssembleState.Failed);
        (await Service(ctx).AssembleSourceMapsAsync(project.Id, new AssembleRequest("../../x", [Sha1(chunk)]), null)).State.Should().Be(AssembleState.Failed);
    }

    [Fact]
    public async Task Chunk_HasToMatchItsName()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        (await Service(ctx).SaveChunkAsync(project.Id, Sha1([1]), new MemoryStream([2]))).Should().BeFalse();
        (await Service(ctx).SaveChunkAsync(project.Id, "../secret", new MemoryStream([2]))).Should().BeFalse();
        (await Service(ctx).SaveChunkAsync(project.Id, Sha1([1]), new MemoryStream(new byte[UploadLimits.ChunkSize + 1]))).Should().BeFalse();
        (await ctx.UploadChunks.AnyAsync(c => c.ProjectId == project.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task OldChunks_AreDeletedWithTheirFiles()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        byte[] old = [1, 2], recent = [3, 4];
        await Service(ctx).SaveChunkAsync(project.Id, Sha1(old), new MemoryStream(old));
        _now = _now.AddHours(20);
        await Service(ctx).SaveChunkAsync(project.Id, Sha1(recent), new MemoryStream(recent));
        _now = _now.AddHours(5);

        await Chunks(ctx).DeleteOldAsync(default);

        (await ctx.UploadChunks.Where(c => c.ProjectId == project.Id).Select(c => c.Checksum).ToListAsync()).Should().Equal(Sha1(recent));
        Directory.GetFiles(_directory, "*", SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Fact]
    public async Task AnnouncedRelease_ResolvesIssuesWithItsFirstEventOnly()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        await ctx.Issues.Where(i => i.Id == issue.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, IssueStatus.ResolvedInFuture));

        await Service(ctx).CreateReleaseAsync(project.Id, "shop@3");
        (await StatusAsync()).Should().Be(IssueStatus.ResolvedInFuture);

        var seen = _now.AddHours(3);
        await using var later = Ctx();
        var cache = Substitute.For<IReleaseCache>();
        var release = (await new ReleaseService(later, cache).GetOrCreateReleasesAsync(project.Id, new Dictionary<string, DateTime> { ["shop@3"] = seen })).Single();
        release.FirstSeenAt.Should().Be(seen);
        (await StatusAsync()).Should().Be(IssueStatus.Resolved);

        async Task<IssueStatus> StatusAsync()
        {
            await using var check = Ctx();
            return await check.Issues.Where(i => i.Id == issue.Id).Select(i => i.Status).SingleAsync();
        }
    }
}
