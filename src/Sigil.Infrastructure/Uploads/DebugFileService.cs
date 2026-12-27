using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Uploads;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Extensions;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Symbolication;

namespace Sigil.Infrastructure.Uploads;

internal class DebugFileService(
    SigilDbContext dbContext, IFileStorage storage, ChunkStore chunks, IOptions<SymbolicatorOptions> options, IDateTime dateTime, ILogger<DebugFileService> logger)
    : IDebugFileService, IDebugFileStore
{
    public const long MaxFileSize = 2L * 1024 * 1024 * 1024;
    private const long MaxMappingSize = 512L * 1024 * 1024;
    private const int MaxNameLength = 500;
    private const int MaxDebugIdLength = 100;
    private const string MappingName = "mapping.txt";

    private long MaxBytes => options.Value.MaxDebugFilesMegabytes * 1024L * 1024;

    public bool IsEnabled => options.Value.IsEnabled;

    // ── List and delete ───────────────────────────────────────────────────────

    public async Task<DebugFileList> ListAsync(int projectId, int page, int pageSize)
    {
        (page, pageSize) = (Math.Max(1, page), Math.Clamp(pageSize, 1, 100));
        var ofProject = dbContext.DebugFiles.Where(f => f.ProjectId == projectId);
        var files = await ofProject.OrderByDescending(f => f.UploadedAt).ThenByDescending(f => f.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(f => new DebugFileInfo(f.Id, f.Name, f.DebugId, f.Kind, f.Size, f.UploadedAt)).ToListAsync();
        return new DebugFileList(IsEnabled, await ofProject.SumAsync(f => f.StoredSize), MaxBytes,
            new PagedResponse<DebugFileInfo>(files, await ofProject.CountAsync(), page, pageSize));
    }

    public async Task<bool> DeleteAsync(int projectId, long id)
    {
        if (await dbContext.DebugFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && f.ProjectId == projectId) is not { } file) return false;

        await DeleteAsync(file, default);
        return true;
    }

    /// <summary>Deletes the files of projects that are gone.</summary>
    public async Task DeleteOrphansAsync(CancellationToken ct)
    {
        foreach (var file in await dbContext.DebugFiles.AsNoTracking().Where(f => !dbContext.Projects.Any(p => p.Id == f.ProjectId)).ToListAsync(ct))
            await DeleteAsync(file, ct);
    }

    private async Task DeleteAsync(DebugFile file, CancellationToken ct)
    {
        // The content goes first, so that a failure leaves the row that leads to it
        await storage.DeleteAsync(file.StorageKey, ct);
        await dbContext.DebugFiles.Where(f => f.Id == file.Id).ExecuteDeleteAsync(ct);
    }

    // ── Hand out ──────────────────────────────────────────────────────────────

    public Task<List<DebugFileInfo>> FindAsync(int projectId, string debugId)
    {
        debugId = debugId.ToLowerInvariant();
        return dbContext.DebugFiles
            .Where(f => f.ProjectId == projectId && f.DebugId == debugId)
            .OrderByDescending(f => f.Id)
            .Select(f => new DebugFileInfo(f.Id, f.Name, f.DebugId, f.Kind, f.Size, f.UploadedAt))
            .ToListAsync();
    }

    public async Task<Stream?> OpenAsync(int projectId, long id, CancellationToken ct = default)
    {
        string? key = await dbContext.DebugFiles.Where(f => f.Id == id && f.ProjectId == projectId).Select(f => f.StorageKey).FirstOrDefaultAsync(ct);
        return key is null ? null : await storage.OpenAsync(key, ct);
    }

    // ── Take ──────────────────────────────────────────────────────────────────

    public async Task<(AssembleResult Result, DebugFileInfo? File)> AssembleAsync(int projectId, DebugFileUpload upload, CancellationToken ct = default)
    {
        string checksum = upload.Content.Checksum;
        if ((Normalize(upload.DebugId) ?? IdInName(upload.Name)) is not { } debugId)
            return (AssembleResult.Failed("The file has no debug ID, so no event could be matched with it."), null);
        if (await FindStoredAsync(projectId, checksum, debugId, ct) is { } known) return (AssembleResult.Done, known);

        var (file, problem) = await chunks.AssembleAsync(projectId, upload.Content, Math.Min(MaxFileSize, MaxBytes), ct);
        if (file is null) return (problem!, null);

        await using (file)
        {
            var start = new byte[DebugFileFormat.BytesNeeded];
            int read = await file.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, ct);
            if (DebugFileFormat.Detect(start.AsSpan(0, read), upload.Name) is not { } kind)
                return (AssembleResult.Failed($"{upload.Name} is not a debug file that Sigil knows."), null);

            file.Position = 0;
            return (AssembleResult.Done, await StoreAsync(projectId, kind == DebugFileKind.ProguardMapping ? MappingName : upload.Name, debugId, kind, checksum, file, ct));
        }
    }

    public async Task<(IReadOnlyList<DebugFileInfo> Files, string? Problem)> StoreProguardArchiveAsync(int projectId, Stream archive, CancellationToken ct = default)
    {
        var stored = new List<DebugFileInfo>();
        try
        {
            using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => DebugFileFormat.Detect([], e.FullName) == DebugFileKind.ProguardMapping))
            {
                if (IdInName(entry.FullName) is not { } debugId) return (stored, $"The name {entry.Name} is not a debug ID.");

                await using var content = CreateTemporaryFile();
                await using (var packed = entry.Open())
                {
                    if (!await packed.TryCopyToAsync(content, MaxMappingSize, ct)) return (stored, $"A mapping can have up to {MaxMappingSize / 1024 / 1024} MB.");
                }

                content.Position = 0;
                string checksum = Convert.ToHexStringLower(await SHA1.HashDataAsync(content, ct));
                content.Position = 0;
                stored.Add(await FindStoredAsync(projectId, checksum, debugId, ct)
                    ?? await StoreAsync(projectId, MappingName, debugId, DebugFileKind.ProguardMapping, checksum, content, ct));
            }
        }
        catch (InvalidDataException)
        {
            return (stored, "The upload is not a readable zip archive.");
        }

        return stored.Count > 0 ? (stored, null) : (stored, "The archive has no ProGuard mapping. Upload other debug files with a current version of sentry-cli.");
    }

    private async Task<DebugFileInfo> StoreAsync(int projectId, string name, string debugId, DebugFileKind kind, string checksum, Stream content, CancellationToken ct)
    {
        await using var packed = CreateTemporaryFile();
        await using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            await content.CopyToAsync(gzip, ct);
        await MakeRoomAsync(projectId, packed.Length, ct);

        var file = new DebugFile
        {
            ProjectId = projectId, DebugId = debugId, Kind = kind, Checksum = checksum, UploadedAt = dateTime.UtcNow,
            Name = Path.GetFileName(name.Replace('\\', '/')).Truncate(MaxNameLength), Size = content.Length, StoredSize = packed.Length,
            StorageKey = $"debug-files/{projectId}/{Guid.NewGuid():N}",
        };

        // The content comes first here, as Symbolicator asks for a file as soon as there is a row
        packed.Position = 0;
        await storage.SaveAsync(file.StorageKey, packed, ct);
        dbContext.DebugFiles.Add(file);
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request stored the same file at the same time
            dbContext.Entry(file).State = EntityState.Detached;
            await storage.DeleteAsync(file.StorageKey, CancellationToken.None);
            if (await FindStoredAsync(projectId, checksum, debugId, ct) is { } other) return other;
            throw;
        }

        return ToInfo(file);
    }

    private async Task MakeRoomAsync(int projectId, long size, CancellationToken ct)
    {
        long excess = await dbContext.DebugFiles.Where(f => f.ProjectId == projectId).SumAsync(f => f.StoredSize, ct) + size - MaxBytes;
        if (excess <= 0) return;

        foreach (var oldest in await dbContext.DebugFiles.AsNoTracking().Where(f => f.ProjectId == projectId).OrderBy(f => f.Id).ToListAsync(ct))
        {
            if (excess <= 0) return;

            await DeleteAsync(oldest, ct);
            excess -= oldest.StoredSize;
            logger.LogWarning("Deleted the debug file {Name} of project {ProjectId}, as its room of {Megabytes} MB is used up.", oldest.Name, projectId, options.Value.MaxDebugFilesMegabytes);
        }
    }

    private async Task<DebugFileInfo?> FindStoredAsync(int projectId, string checksum, string debugId, CancellationToken ct) =>
        await dbContext.DebugFiles.AsNoTracking().FirstOrDefaultAsync(f => f.ProjectId == projectId && f.Checksum == checksum && f.DebugId == debugId, ct) is { } file
            ? ToInfo(file)
            : null;

    private static DebugFileInfo ToInfo(DebugFile f) => new(f.Id, f.Name, f.DebugId, f.Kind, f.Size, f.UploadedAt);

    /// <summary>A debug ID is a UUID, for Windows with a number behind it.</summary>
    private static string? Normalize(string? debugId) =>
        debugId?.Trim().ToLowerInvariant() is { Length: >= 36 and <= MaxDebugIdLength } id && Guid.TryParse(id[..36], out _) ? id : null;

    /// <summary>Mappings have their ID only in the name of the file.</summary>
    private static string? IdInName(string name) =>
        DebugFileFormat.Detect([], name) == DebugFileKind.ProguardMapping ? Normalize(Path.GetFileNameWithoutExtension(name)) : null;

    private static FileStream CreateTemporaryFile() =>
        new(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
}
