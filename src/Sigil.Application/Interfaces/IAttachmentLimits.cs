namespace Sigil.Application.Interfaces;

/// <summary>How much room the files of a project may take.</summary>
public interface IAttachmentLimits
{
    /// <summary>The largest file that is stored. Zero turns attachments off.</summary>
    long MaxFileBytes(int projectId);

    /// <summary>All files of the project together. Above it, the oldest are deleted.</summary>
    long MaxTotalBytes(int projectId);
}
