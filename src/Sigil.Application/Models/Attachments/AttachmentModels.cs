using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Attachments;

/// <param name="IsImage">Whether a browser can show it as an image.</param>
public record AttachmentResponse(long Id, string Name, string? ContentType, AttachmentKind Kind, long Size, bool IsImage);

/// <summary>An opened file. The reader disposes of the stream.</summary>
public record AttachmentContent(string Name, long Size, Stream Content);
