using System.ComponentModel.DataAnnotations;

namespace Sigil.Domain.Entities;

/// <summary>A part of a file that a build is uploading. It waits in the file storage until the file is put together.</summary>
public class UploadChunk
{
    public long Id { get; set; }

    public int ProjectId { get; set; }

    /// <summary>SHA-1 of the content, in hexadecimal, which is how <c>sentry-cli</c> names it.</summary>
    [MaxLength(40)]
    public required string Checksum { get; set; }

    public DateTime CreatedAt { get; set; }

    public string StorageKey => $"chunks/{ProjectId}/{Checksum}";
}
