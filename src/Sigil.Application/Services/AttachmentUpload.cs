using Sigil.Domain.Enums;

namespace Sigil.Application.Services;

/// <summary>A file that arrived with an event.</summary>
/// <param name="EventId">Id the SDK gave the event.</param>
public sealed record AttachmentUpload(string EventId, string Name, string? ContentType, AttachmentKind Kind, byte[] Content)
{
    public const int MaxEventIdLength = 64;
    public const int MaxNameLength = 255;
    public const int MaxContentTypeLength = 100;

    /// <summary>Takes the file out of an <c>attachment</c> item, or returns <c>null</c> when nobody could find or use it.</summary>
    public static AttachmentUpload? Read(EnvelopeItem item, string? eventId)
    {
        eventId = eventId?.Trim();
        if (eventId is null or "" or { Length: > MaxEventIdLength } || item.Payload.IsEmpty) return null;

        string? contentType = Clean(item.ContentType, MaxContentTypeLength);
        return new AttachmentUpload(
            eventId,
            Clean(Path.GetFileName(item.FileName?.Replace('\\', '/')), MaxNameLength) ?? "attachment",
            contentType,
            item.AttachmentType switch
            {
                "event.view_hierarchy" => AttachmentKind.ViewHierarchy,
                MinidumpEvent.AttachmentType => AttachmentKind.Minidump,
                "event.applecrashreport" => AttachmentKind.AppleCrashReport,
                _ => AttachmentKind.File,
            },
            // A copy, as the rest of the request should not stay in memory with it
            item.Payload.ToArray());
    }

    private static string? Clean(string? text, int maxLength)
    {
        if (text is null) return null;

        string cleaned = string.Concat(text.Where(c => !char.IsControl(c))).Trim();
        return cleaned.Length == 0 ? null : cleaned.Length <= maxLength ? cleaned : cleaned[^maxLength..];
    }
}
