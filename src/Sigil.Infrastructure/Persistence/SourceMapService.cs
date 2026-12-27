using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceMaps;
using Sigil.Domain.Entities;
using Sigil.Domain.Extensions;
using Sigil.Infrastructure.Uploads;

namespace Sigil.Infrastructure.Persistence;

internal class SourceMapService(SigilDbContext dbContext, ICompressionService compression, IDateTime dateTime, IReleaseService releases) : ISourceMapService
{
    private const long MaxFileSizeBytes = 50L * 1024 * 1024;   // 50 MB
    private const long MaxTotalSizeBytes = 200L * 1024 * 1024; // 200 MB, of a release or of one archive
    private const int MaxListedWithoutRelease = 200;
    private const int MaxPathLength = 1000;

    public async Task<SourceMapUploadResult> UploadAsync(
        int projectId, string releaseName, string minifiedFilePath, Stream mapStream)
    {
        // Read stream
        using var ms = new MemoryStream();
        await mapStream.CopyToAsync(ms);
        var rawBytes = ms.ToArray();

        if (rawBytes.LongLength > MaxFileSizeBytes)
            throw new InvalidOperationException($"Source map exceeds maximum size of {MaxFileSizeBytes / 1024 / 1024} MB.");

        var rawText = System.Text.Encoding.UTF8.GetString(rawBytes);
        ValidateSourceMap(rawText);

        var release = await GetOrCreateReleaseAsync(projectId, releaseName);

        // Enforce total per-release size
        var totalExisting = await dbContext.SourceMaps
            .Where(s => s.ReleaseId == release.Id && s.DebugId == null && s.MinifiedFilePath != minifiedFilePath)
            .SumAsync(s => s.OriginalSize);

        if (totalExisting + rawBytes.LongLength > MaxTotalSizeBytes)
            throw new InvalidOperationException("Uploading this source map would exceed the 200 MB per-release limit.");

        var compressed = compression.CompressString(rawText);

        // Upsert on (ReleaseId, MinifiedFilePath)
        var existing = await dbContext.SourceMaps
            .FirstOrDefaultAsync(s => s.ReleaseId == release.Id && s.MinifiedFilePath == minifiedFilePath && s.DebugId == null);

        SourceMap sourceMap;
        if (existing != null)
        {
            existing.CompressedMapData = compressed;
            existing.OriginalSize = rawBytes.LongLength;
            existing.UploadedAt = dateTime.UtcNow;
            dbContext.SourceMaps.Update(existing);
            sourceMap = existing;
        }
        else
        {
            sourceMap = new SourceMap
            {
                ProjectId = projectId,
                ReleaseId = release.Id,
                MinifiedFilePath = minifiedFilePath,
                OriginalSize = rawBytes.LongLength,
                CompressedMapData = compressed,
                UploadedAt = dateTime.UtcNow
            };
            dbContext.SourceMaps.Add(sourceMap);
        }

        await dbContext.SaveChangesAsync();
        return new SourceMapUploadResult(sourceMap.Id, sourceMap.MinifiedFilePath, sourceMap.OriginalSize);
    }

    /// <summary>
    /// Stores the maps of an archive. A map with a debug ID that the release already has is the same file. Other releases
    /// keep theirs, as their events may name only the path.
    /// </summary>
    /// <returns>How many maps were stored.</returns>
    /// <exception cref="InvalidOperationException">One of them cannot be used. None is stored then.</exception>
    public async Task<int> StoreBundleAsync(int projectId, string? releaseName, IReadOnlyList<SourceMapBundle.Map> maps, CancellationToken ct)
    {
        int? releaseId = releaseName is null ? null : (await GetOrCreateReleaseAsync(projectId, releaseName)).Id;

        var usable = maps.Where(m => m.DebugId is not null || releaseId is not null).DistinctBy(m => m.DebugId?.ToString() ?? m.MinifiedPath).ToList();
        if (usable.Count == 0 && maps.Count > 0)
            throw new InvalidOperationException("No event could be matched to these source maps. Run 'sentry-cli sourcemaps inject' before the upload, or name the release.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        long total = 0;
        foreach (var map in usable)
        {
            string text = await ReadAsync(map, ct);
            long size = System.Text.Encoding.UTF8.GetByteCount(text);
            total += size;
            if (total > MaxTotalSizeBytes)
                throw new InvalidOperationException($"The source maps of one upload are larger than {MaxTotalSizeBytes / 1024 / 1024} MB together.");
            ValidateSourceMap(text);

            string path = map.MinifiedPath.Truncate(MaxPathLength);
            await dbContext.SourceMaps
                .Where(s => map.DebugId != null ? s.ProjectId == projectId && s.DebugId == map.DebugId && s.ReleaseId == releaseId : s.ReleaseId == releaseId && s.MinifiedFilePath == path && s.DebugId == null)
                .ExecuteDeleteAsync(ct);
            var entry = dbContext.SourceMaps.Add(new SourceMap
            {
                ProjectId = projectId, ReleaseId = releaseId, DebugId = map.DebugId, MinifiedFilePath = path,
                OriginalSize = size, CompressedMapData = compression.CompressString(text), UploadedAt = dateTime.UtcNow
            });
            await dbContext.SaveChangesAsync(ct);
            entry.State = EntityState.Detached;
        }

        await transaction.CommitAsync(ct);
        return usable.Count;
    }

    /// <summary>Reads a file of an archive, without trusting the size the archive gives.</summary>
    private static async Task<string> ReadAsync(SourceMapBundle.Map map, CancellationToken ct)
    {
        using var content = new MemoryStream();
        await using var stream = map.Content.Open();
        if (!await stream.TryCopyToAsync(content, MaxFileSizeBytes, ct))
            throw new InvalidOperationException($"The source map of {map.MinifiedPath} is larger than {MaxFileSizeBytes / 1024 / 1024} MB.");

        return System.Text.Encoding.UTF8.GetString(content.GetBuffer(), 0, (int)content.Length);
    }

    public async Task<List<SourceMapInfo>> ListAsync(int releaseId)
    {
        return await dbContext.SourceMaps
            .Where(s => s.ReleaseId == releaseId)
            .OrderBy(s => s.MinifiedFilePath)
            .Select(s => new SourceMapInfo(s.Id, s.MinifiedFilePath, s.OriginalSize, s.UploadedAt, s.DebugId))
            .ToListAsync();
    }

    public async Task<List<SourceMapInfo>> ListByReleaseNameAsync(int projectId, string releaseName)
    {
        return await dbContext.SourceMaps
            .Where(s => s.Release!.ProjectId == projectId && s.Release.RawName == releaseName)
            .OrderBy(s => s.MinifiedFilePath)
            .Select(s => new SourceMapInfo(s.Id, s.MinifiedFilePath, s.OriginalSize, s.UploadedAt, s.DebugId))
            .ToListAsync();
    }

    public async Task<List<SourceMapInfo>> ListWithoutReleaseAsync(int projectId)
    {
        return await dbContext.SourceMaps
            .Where(s => s.ProjectId == projectId && s.ReleaseId == null)
            .OrderByDescending(s => s.UploadedAt).ThenBy(s => s.MinifiedFilePath)
            .Take(MaxListedWithoutRelease)
            .Select(s => new SourceMapInfo(s.Id, s.MinifiedFilePath, s.OriginalSize, s.UploadedAt, s.DebugId))
            .ToListAsync();
    }

    public async Task<bool> DeleteAsync(int projectId, int sourceMapId)
    {
        var deleted = await dbContext.SourceMaps.Where(s => s.Id == sourceMapId && s.ProjectId == projectId).ExecuteDeleteAsync();
        return deleted > 0;
    }

    public async Task<bool> HasSourceMapsAsync(int releaseId)
    {
        return await dbContext.SourceMaps.AnyAsync(s => s.ReleaseId == releaseId);
    }

    private static void ValidateSourceMap(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || (!doc.RootElement.TryGetProperty("mappings", out _) && !doc.RootElement.TryGetProperty("sections", out _)))
                throw new InvalidOperationException("Invalid source map: missing \"mappings\" field.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Invalid source map: file is not valid JSON.");
        }
    }

    private Task<Release> GetOrCreateReleaseAsync(int projectId, string releaseName) =>
        releases.AnnounceReleaseAsync(projectId, releaseName, dateTime.UtcNow);
}
