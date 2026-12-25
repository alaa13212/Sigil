using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Storage;
using Sigil.Infrastructure.Symbolication;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Uploads;

namespace Sigil.Infrastructure.Tests.Uploads;

[Collection(DbCollection)]
public sealed class DebugFileServiceTests(TestDatabaseFixture fixture) : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("sigil-debug-files-").FullName;

    public void Dispose() => Directory.Delete(_directory, true);

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private DebugFileService Service(SigilDbContext ctx, int maxMegabytes = 10)
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTime.UtcNow);
        var storage = new LocalFileStorage(Options.Create(new FileStorageOptions { Path = _directory }));
        return new DebugFileService(ctx, storage, new ChunkStore(ctx, storage, clock),
            Options.Create(new SymbolicatorOptions { MaxDebugFilesMegabytes = maxMegabytes }), clock, NullLogger<DebugFileService>.Instance);
    }

    private async Task<(AssembleResult Result, DebugFileInfo? File)> UploadAsync(SigilDbContext ctx, int projectId, string name, string? debugId, byte[] content, int maxMegabytes = 10)
    {
        string checksum = Convert.ToHexStringLower(SHA1.HashData(content));
        var storage = new LocalFileStorage(Options.Create(new FileStorageOptions { Path = _directory }));
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTime.UtcNow);
        await new ChunkStore(ctx, storage, clock).SaveAsync(projectId, checksum, new MemoryStream(content), CancellationToken.None);
        return await Service(ctx, maxMegabytes).AssembleAsync(projectId, new DebugFileUpload(name, debugId, new AssembleRequest(checksum, [checksum])));
    }

    [Theory]
    [InlineData("7F454C4602010100", DebugFileKind.Elf)]
    [InlineData("CFFAEDFE07000001", DebugFileKind.MachO)]
    [InlineData("CAFEBABE00000002", DebugFileKind.MachO)]
    [InlineData("4D5A900003000000", DebugFileKind.Pe)]
    [InlineData("42534A4201000100", DebugFileKind.PortablePdb)]
    [InlineData("0061736D01000000", DebugFileKind.Wasm)]
    [InlineData("5359534202000000", DebugFileKind.SourceBundle)]
    [InlineData("4D4F44554C45204C", DebugFileKind.Breakpad)]
    [InlineData("7B2263726F737322", DebugFileKind.Il2Cpp)]
    [InlineData("504B030414000000", null)]
    [InlineData("7F45", null)]
    [InlineData("", null)]
    public void Format_IsToldByTheFirstBytes(string hex, DebugFileKind? expected) =>
        DebugFileFormat.Detect(Convert.FromHexString(hex), "any").Should().Be(expected);

    [Fact]
    public async Task File_IsStoredOnce_AndFoundByItsDebugId()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        string debugId = Guid.NewGuid().ToString();
        byte[] content = [0x7F, .. "ELF and more"u8];

        var (result, file) = await UploadAsync(ctx, project.Id, "/build/libgame.so", debugId.ToUpperInvariant(), content);
        result.State.Should().Be(AssembleState.Done);
        (await UploadAsync(ctx, project.Id, "libgame.so", debugId, content)).File!.Id.Should().Be(file!.Id);

        (await Service(ctx).FindAsync(project.Id, debugId)).Should().ContainSingle().Which.Should().Match<DebugFileInfo>(f => f.Name == "libgame.so" && f.Kind == DebugFileKind.Elf && f.SymbolType == "elf");
        await using (var stored = await Service(ctx).OpenAsync(project.Id, file.Id))
        await using (var unpacked = new GZipStream(stored!, CompressionMode.Decompress))
        {
            using var copy = new MemoryStream();
            await unpacked.CopyToAsync(copy);
            copy.ToArray().Should().Equal(content);
        }

        (await Service(ctx).OpenAsync(project.Id + 1, file.Id)).Should().BeNull();
        (await Service(ctx).DeleteAsync(project.Id + 1, file.Id)).Should().BeFalse();
        (await Service(ctx).DeleteAsync(project.Id, file.Id)).Should().BeTrue();
        (await Service(ctx).ListAsync(project.Id, 1, 25)).Should().Match<DebugFileList>(l => l.StoredBytes == 0 && l.Files.TotalCount == 0 && !l.Enabled);
        Directory.EnumerateFiles(Path.Combine(_directory, "debug-files"), "*", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Fact]
    public async Task FileNobodyCanUse_IsRefusedWithTheReason()
    {
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;

        (await UploadAsync(ctx, projectId, "a.zip", Guid.NewGuid().ToString(), "PK??"u8.ToArray())).Result.Problem.Should().Contain("a.zip");
        (await UploadAsync(ctx, projectId, "a.so", null, [0x7F, .. "ELF"u8])).Result.Problem.Should().Contain("debug ID");
    }

    [Fact]
    public async Task Mapping_HasItsIdInItsName()
    {
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;
        var (first, second) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        (await UploadAsync(ctx, projectId, $"proguard/{first}.txt", null, "a -> b:"u8.ToArray())).Result.State.Should().Be(AssembleState.Done);

        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            await using var entry = archive.CreateEntry($"proguard/{second}.txt").Open();
            entry.Write("a -> b:"u8);
        }

        zip.Position = 0;
        var (files, problem) = await Service(ctx).StoreProguardArchiveAsync(projectId, zip);

        problem.Should().BeNull();
        files.Should().ContainSingle().Which.DebugId.Should().Be(second);
        (await Service(ctx).FindAsync(projectId, first)).Should().ContainSingle().Which.Should().Match<DebugFileInfo>(f => f.Name == "mapping.txt" && f.SymbolType == "proguard");
        (await Service(ctx).StoreProguardArchiveAsync(projectId, new MemoryStream(Encoding.ASCII.GetBytes("no zip")))).Problem.Should().Contain("zip");
    }

    [Fact]
    public async Task OldestFiles_MakeRoomForNewOnes()
    {
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;
        // Random, so that it does not get smaller
        byte[] Large() => [0x7F, .. "ELF"u8, .. RandomNumberGenerator.GetBytes(600 * 1024)];

        var first = (await UploadAsync(ctx, projectId, "1.so", Guid.NewGuid().ToString(), Large(), 1)).File!;
        var second = (await UploadAsync(ctx, projectId, "2.so", Guid.NewGuid().ToString(), Large(), 1)).File!;

        (await Service(ctx).ListAsync(projectId, 1, 25)).Files.Items.Select(f => f.Id).Should().Equal(second.Id).And.NotContain(first.Id);
    }
}
