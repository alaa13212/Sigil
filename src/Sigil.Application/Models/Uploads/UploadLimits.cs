namespace Sigil.Application.Models.Uploads;

public static class UploadLimits
{
    /// <summary>Size of the parts in which a file is uploaded.</summary>
    public const int ChunkSize = 8 * 1024 * 1024;
}
