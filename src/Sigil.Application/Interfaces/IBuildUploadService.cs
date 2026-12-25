using Sigil.Application.Models.Uploads;

namespace Sigil.Application.Interfaces;

/// <summary>Takes what <c>sentry-cli</c> and the Sentry build plugins upload.</summary>
public interface IBuildUploadService
{
    /// <param name="checksum">SHA-1 the client gave the chunk.</param>
    /// <returns>False if the content does not have that checksum.</returns>
    Task<bool> SaveChunkAsync(int projectId, string checksum, Stream content, CancellationToken ct = default);

    /// <summary>Stores the source maps of an uploaded bundle.</summary>
    /// <param name="releaseName">Release they belong to, or <c>null</c> to find them by their debug ID only.</param>
    Task<AssembleResult> AssembleSourceMapsAsync(int projectId, AssembleRequest request, string? releaseName, CancellationToken ct = default);

    /// <summary>Makes a release known before its first event.</summary>
    Task CreateReleaseAsync(int projectId, string releaseName);
}
