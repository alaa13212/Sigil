using Sigil.Application.Models.SourceCode;

namespace Sigil.Application.Models.SourceMaps;

public record SourceMapUploadResult(int Id, string MinifiedFilePath, long OriginalSize);

public record SourceMapInfo(int Id, string MinifiedFilePath, long OriginalSize, DateTime UploadedAt, Guid? DebugId = null);

/// <param name="Lines">The code around the line, if the map contains the original files.</param>
public record ResolvedFrame(string OriginalFilename, int OriginalLine, int OriginalColumn, string? OriginalFunction, IReadOnlyList<SourceLine>? Lines = null);
