using Sigil.Application.Models.SourceMaps;

namespace Sigil.Application.Interfaces;

public interface ISourceMapService
{
    Task<SourceMapUploadResult> UploadAsync(int projectId, string releaseName, string minifiedFilePath, Stream mapStream);
    Task<List<SourceMapInfo>> ListAsync(int releaseId);
    Task<List<SourceMapInfo>> ListByReleaseNameAsync(int projectId, string releaseName);

    /// <summary>Lists the maps that were uploaded without a release, the newest first.</summary>
    Task<List<SourceMapInfo>> ListWithoutReleaseAsync(int projectId);
    Task<bool> DeleteAsync(int projectId, int sourceMapId);
    Task<bool> HasSourceMapsAsync(int releaseId);
}
