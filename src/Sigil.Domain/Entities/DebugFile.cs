using System.ComponentModel.DataAnnotations;
using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

/// <summary>
/// A file of a build that makes the stack traces of a native or obfuscated app readable. The database does not delete it
/// with its project, as its content has to be deleted too.
/// </summary>
public class DebugFile
{
    public long Id { get; set; }

    public int ProjectId { get; set; }

    /// <summary>Id of the build the file belongs to, in lower case. SDKs send the same with an event.</summary>
    [MaxLength(100)]
    public required string DebugId { get; set; }

    public DebugFileKind Kind { get; set; }

    [MaxLength(500)]
    public required string Name { get; set; }

    /// <summary>Size before it was compressed for the storage.</summary>
    public long Size { get; set; }

    /// <summary>What it takes in the storage.</summary>
    public long StoredSize { get; set; }

    /// <summary>SHA-1 of the content, in hexadecimal.</summary>
    [MaxLength(40)]
    public required string Checksum { get; set; }

    /// <summary>Where the file storage keeps the content, compressed with gzip.</summary>
    [MaxLength(200)]
    public required string StorageKey { get; set; }

    public DateTime UploadedAt { get; set; }
}
