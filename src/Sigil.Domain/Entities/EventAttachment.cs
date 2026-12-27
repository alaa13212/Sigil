using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

/// <summary>
/// A file the SDK sent with an event. It arrives before the event is digested, so it knows the event only by the id of
/// the SDK. The database does not delete it with its event or project, as its file has to be deleted too.
/// </summary>
public class EventAttachment
{
    public long Id { get; set; }

    public int ProjectId { get; set; }

    /// <summary>Id the SDK gave the event, as in <see cref="CapturedEvent.EventId"/>.</summary>
    public required string EventId { get; set; }

    public required string Name { get; set; }

    /// <summary>What the SDK says the file is. Not to be trusted.</summary>
    public string? ContentType { get; set; }

    public AttachmentKind Kind { get; set; }

    public long Size { get; set; }

    /// <summary>Where the file storage keeps the content.</summary>
    public required string StorageKey { get; set; }

    /// <summary>Same as that of the envelope the file arrived in.</summary>
    public DateTime ReceivedAt { get; set; }
}
