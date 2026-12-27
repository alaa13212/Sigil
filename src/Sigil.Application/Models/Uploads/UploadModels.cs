using System.Text.Json.Serialization;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Uploads;

public record UploadTokenSummary(int Id, string Name, DateTime CreatedAt, DateTime? LastUsedAt);

/// <summary>A new upload token. The token is in this answer only.</summary>
public record UploadTokenCreated(int Id, string Name, string Token);

public record CreateUploadTokenRequest(string Name);

/// <summary>The project an upload token opens.</summary>
/// <param name="Slug">Its name in the form <c>sentry-cli</c> takes, which works as well as the id.</param>
public record UploadProject(int Id, string Name, string Slug);

/// <summary>Asks to put a file together from its chunks.</summary>
/// <param name="Checksum">SHA-1 of the whole file.</param>
/// <param name="Chunks">SHA-1 of its parts, in order.</param>
public record AssembleRequest(string Checksum, IReadOnlyList<string> Chunks);

public enum AssembleState { MissingChunks, Done, Failed }

/// <param name="Missing">Chunks that have to be uploaded first.</param>
/// <param name="Problem">Why the file cannot be used, for the person who uploads it.</param>
public record AssembleResult(AssembleState State, IReadOnlyList<string> Missing, string? Problem = null)
{
    public static readonly AssembleResult Done = new(AssembleState.Done, []);
    public static AssembleResult Failed(string problem) => new(AssembleState.Failed, [], problem);
}

/// <param name="DebugId">Id of the build, as the tool read it from the file.</param>
public record DebugFileUpload(string Name, string? DebugId, AssembleRequest Content);

public record DebugFileInfo(long Id, string Name, string DebugId, DebugFileKind Kind, long Size, DateTime UploadedAt)
{
    /// <summary>Name of the format in the API of Sentry.</summary>
    [JsonIgnore]
    public string SymbolType => Kind == DebugFileKind.ProguardMapping ? "proguard" : Kind.ToString().ToLowerInvariant();
}

/// <param name="Enabled">Whether the service that reads these files is set up.</param>
/// <param name="StoredBytes">What all files of the project take in the storage.</param>
public record DebugFileList(bool Enabled, long StoredBytes, long MaxBytes, PagedResponse<DebugFileInfo> Files);
