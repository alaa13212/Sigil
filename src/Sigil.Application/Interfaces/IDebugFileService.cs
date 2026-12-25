using Sigil.Application.Models.Uploads;

namespace Sigil.Application.Interfaces;

/// <summary>The files that make stack traces of native and obfuscated apps readable.</summary>
public interface IDebugFileService
{
    Task<DebugFileList> ListAsync(int projectId, int page, int pageSize);
    Task<bool> DeleteAsync(int projectId, long id);
}

/// <summary>Takes and hands out debug files.</summary>
public interface IDebugFileStore
{
    /// <summary>Whether the service that reads these files is set up. Without it, there is no use for them.</summary>
    bool IsEnabled { get; }

    /// <summary>Stores a file whose chunks were uploaded before.</summary>
    Task<(AssembleResult Result, DebugFileInfo? File)> AssembleAsync(int projectId, DebugFileUpload upload, CancellationToken ct = default);

    /// <summary>Stores the ProGuard mappings of a zip file, in which each is <c>proguard/{debug id}.txt</c>.</summary>
    /// <returns>The files, or why the upload cannot be used.</returns>
    Task<(IReadOnlyList<DebugFileInfo> Files, string? Problem)> StoreProguardArchiveAsync(int projectId, Stream archive, CancellationToken ct = default);

    Task<List<DebugFileInfo>> FindAsync(int projectId, string debugId);

    /// <returns>The file, compressed with gzip.</returns>
    Task<Stream?> OpenAsync(int projectId, long id, CancellationToken ct = default);
}
