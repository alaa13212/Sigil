using Sigil.Application.Services;

namespace Sigil.Application.Interfaces;

/// <summary>Takes in files that arrive with events.</summary>
public interface IAttachmentRecorder
{
    /// <summary>Keeps a file until it is stored.</summary>
    /// <returns><c>false</c> when the project takes no files of that size, or too many wait already.</returns>
    bool Record(int projectId, AttachmentUpload upload, DateTime receivedAt);
}
