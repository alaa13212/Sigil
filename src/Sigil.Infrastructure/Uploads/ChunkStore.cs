using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Uploads;

/// <summary>Keeps the parts of uploaded files until the file is put together.</summary>
internal partial class ChunkStore(SigilDbContext dbContext, IFileStorage storage, IDateTime dateTime)
{
    /// <summary>A chunk that is still here has another chance to be used, as an interrupted upload continues where it stopped.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    public static bool IsChecksum(string? text) => text is not null && Sha1().IsMatch(text);

    public async Task<bool> SaveAsync(int projectId, string checksum, Stream content, CancellationToken ct)
    {
        if (!IsChecksum(checksum)) return false;

        using var buffer = new MemoryStream();
        if (!await content.TryCopyToAsync(buffer, UploadLimits.ChunkSize, ct)) return false;

        buffer.Position = 0;
        if (Convert.ToHexStringLower(await SHA1.HashDataAsync(buffer, ct)) != checksum) return false;

        // The row comes first: without it, nobody would ever delete the file
        var chunk = new UploadChunk { ProjectId = projectId, Checksum = checksum, CreatedAt = dateTime.UtcNow };
        await dbContext.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "UploadChunks" ("ProjectId", "Checksum", "CreatedAt") VALUES ({chunk.ProjectId}, {chunk.Checksum}, {chunk.CreatedAt})
             ON CONFLICT ("ProjectId", "Checksum") DO UPDATE SET "CreatedAt" = EXCLUDED."CreatedAt"
             """, ct);
        buffer.Position = 0;
        await storage.SaveAsync(chunk.StorageKey, buffer, ct);
        return true;
    }

    /// <summary>Puts a file together in a temporary file that is gone once it is closed.</summary>
    /// <returns>The file, or why there is none.</returns>
    public async Task<(Stream? File, AssembleResult? Problem)> AssembleAsync(int projectId, AssembleRequest request, long maxSize, CancellationToken ct)
    {
        if (!IsChecksum(request.Checksum) || request.Chunks.Count == 0 || !request.Chunks.All(IsChecksum))
            return (null, AssembleResult.Failed("The request has no valid checksums."));

        var known = await dbContext.UploadChunks.Where(c => c.ProjectId == projectId && request.Chunks.Contains(c.Checksum)).Select(c => c.Checksum).ToListAsync(ct);
        var missing = request.Chunks.Except(known).ToList();
        if (missing.Count > 0) return (null, new AssembleResult(AssembleState.MissingChunks, missing));

        var file = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            foreach (string checksum in request.Chunks)
            {
                await using var chunk = await storage.OpenAsync(new UploadChunk { ProjectId = projectId, Checksum = checksum }.StorageKey, ct);
                if (chunk is null) return await RefuseAsync(new AssembleResult(AssembleState.MissingChunks, [checksum]));

                await chunk.CopyToAsync(file, ct);
                if (file.Length > maxSize) return await RefuseAsync(AssembleResult.Failed($"The file is larger than {maxSize / 1024 / 1024} MB."));
            }

            file.Position = 0;
            if (Convert.ToHexStringLower(await SHA1.HashDataAsync(file, ct)) != request.Checksum)
                return await RefuseAsync(AssembleResult.Failed("The file does not have the checksum that was sent with it."));

            file.Position = 0;
            return (file, null);
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }

        async Task<(Stream?, AssembleResult?)> RefuseAsync(AssembleResult problem)
        {
            await file.DisposeAsync();
            return (null, problem);
        }
    }

    public async Task DeleteOldAsync(CancellationToken ct)
    {
        var cutoff = dateTime.UtcNow - MaxAge;
        foreach (var chunk in await dbContext.UploadChunks.AsNoTracking().Where(c => c.CreatedAt < cutoff).ToListAsync(ct))
        {
            await storage.DeleteAsync(chunk.StorageKey, ct);
            await dbContext.UploadChunks.Where(c => c.Id == chunk.Id).ExecuteDeleteAsync(ct);
        }
    }

    [GeneratedRegex(@"\A[0-9a-f]{40}\z")]
    private static partial Regex Sha1();
}
