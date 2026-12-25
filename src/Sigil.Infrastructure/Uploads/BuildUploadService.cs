using System.IO.Compression;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Uploads;

internal class BuildUploadService(ChunkStore chunks, SourceMapService sourceMaps, IReleaseService releases, IDateTime dateTime) : IBuildUploadService
{
    /// <summary>Largest archive of source maps, compressed.</summary>
    private const long MaxBundleSize = 512L * 1024 * 1024;

    public Task<bool> SaveChunkAsync(int projectId, string checksum, Stream content, CancellationToken ct = default) =>
        chunks.SaveAsync(projectId, checksum, content, ct);

    public async Task<AssembleResult> AssembleSourceMapsAsync(int projectId, AssembleRequest request, string? releaseName, CancellationToken ct = default)
    {
        var (file, problem) = await chunks.AssembleAsync(projectId, request, MaxBundleSize, ct);
        if (file is null) return problem!;

        await using (file)
        {
            try
            {
                using var archive = new ZipArchive(file, ZipArchiveMode.Read);
                await sourceMaps.StoreBundleAsync(projectId, releaseName, SourceMapBundle.Read(archive), ct);
                return AssembleResult.Done;
            }
            catch (InvalidOperationException ex)
            {
                return AssembleResult.Failed(ex.Message);
            }
            catch (InvalidDataException ex)
            {
                return AssembleResult.Failed($"The upload is not a readable zip archive of source maps. {ex.Message}");
            }
        }
    }

    public Task CreateReleaseAsync(int projectId, string releaseName) => releases.AnnounceReleaseAsync(projectId, releaseName, dateTime.UtcNow);
}
