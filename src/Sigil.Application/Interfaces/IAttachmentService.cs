using Sigil.Application.Models.Attachments;

namespace Sigil.Application.Interfaces;

/// <summary>Files that arrived with an event.</summary>
public interface IAttachmentService
{
    Task<List<AttachmentResponse>> GetAttachmentsAsync(long eventId);

    /// <summary>Opens a file of an event, or returns <c>null</c> when it is gone.</summary>
    Task<AttachmentContent?> OpenAsync(long eventId, long attachmentId);
}
