using System.ComponentModel.DataAnnotations;

namespace Sigil.Domain.Entities;

public class SourceMap
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>Not set for a map that is found by its debug ID only.</summary>
    public int? ReleaseId { get; set; }
    public Release? Release { get; set; }

    /// <summary>The build wrote this id into the minified file and into its map, and the SDK sends it with an event.</summary>
    public Guid? DebugId { get; set; }

    [MaxLength(1000)]
    public required string MinifiedFilePath { get; set; }

    public long OriginalSize { get; set; }

    public required byte[] CompressedMapData { get; set; }

    public DateTime UploadedAt { get; set; }
}
