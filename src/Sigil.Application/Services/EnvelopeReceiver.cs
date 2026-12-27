using System.Text;
using System.Text.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Services.Scrubbing;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Domain.Interfaces;

namespace Sigil.Application.Services;

public enum EnvelopeReceipt
{
    Accepted,
    RateLimited,
    QueueFull,
}

/// <summary>
/// Sorts the items of a received envelope by type. Events wait in the database for their digestion, sessions are
/// added to the totals of their release, runs of scheduled jobs go to their monitor, files to the
/// file storage, and items Sigil has no use for are
/// counted and dropped. Only events take a share of the event limit, and
/// sensitive data is removed from them before anything is stored.
/// </summary>
public class EnvelopeReceiver(
    IEventIngestionWorker eventIngestion,
    IRateLimiter rateLimiter,
    IProjectConfigService projectConfig,
    ISigilMetrics metrics,
    IIngestionLossRecorder losses,
    ISessionRecorder sessions,
    ICheckInRecorder checkIns,
    IAttachmentRecorder attachments,
    IDateTime dateTime)
{
    public EnvelopeReceipt Receive(int projectId, ReadOnlyMemory<byte> body)
    {
        try
        {
            return Receive(projectId, Envelope.Read(body));
        }
        catch (JsonException)
        {
            // It may hold an event, so it is kept for the digestion to report
            return ReceiveEvent(projectId, projectConfig.Scrubber(projectId).ScrubText(ToStorable(body)), dateTime.UtcNow);
        }
    }

    public EnvelopeReceipt Receive(int projectId, Envelope envelope)
    {
        foreach (var item in envelope.Items.Where(i => i.Type is not (EnvelopeItemTypes.Event or EnvelopeItemTypes.Attachment)))
        {
            if (!TryRecord(projectId, item))
                metrics.RecordEnvelopeItemDiscarded(item.Type);
        }

        var receivedAt = dateTime.UtcNow;
        var events = envelope.Items.Where(i => i.Type == EnvelopeItemTypes.Event).ToList();
        bool hasMinidump = envelope.Items.Any(MinidumpEvent.IsMinidump);
        if (events.Count == 0 && hasMinidump && envelope.ReadEventId() is { Length: > 0 } eventId)
            events.Add(new EnvelopeItem(EnvelopeItemTypes.Event, Encoding.UTF8.GetBytes(MinidumpEvent.Create(eventId, receivedAt))));

        var receipt = events.Count == 0 ? EnvelopeReceipt.Accepted : ReceiveEvent(projectId, WriteEvents(envelope.Header, events, projectConfig.Scrubber(projectId), hasMinidump), receivedAt);

        // Files without their event are of no use
        if (receipt == EnvelopeReceipt.Accepted)
            ReceiveAttachments(projectId, envelope, receivedAt);
        return receipt;
    }

    private void ReceiveAttachments(int projectId, Envelope envelope, DateTime receivedAt)
    {
        var items = envelope.Items.Where(i => i.Type == EnvelopeItemTypes.Attachment).ToList();
        if (items.Count == 0) return;

        string? eventId = envelope.ReadEventId();
        foreach (var item in items)
        {
            if (AttachmentUpload.Read(item, eventId) is not { } upload || !attachments.Record(projectId, upload, receivedAt))
                metrics.RecordEnvelopeItemDiscarded(item.Type);
        }
    }

    /// <summary>Hands an item other than an event to the code for its type, if there is any and it can be read.</summary>
    private bool TryRecord(int projectId, EnvelopeItem item)
    {
        try
        {
            switch (item.Type)
            {
                case EnvelopeItemTypes.Session or EnvelopeItemTypes.Sessions:
                    sessions.Record(projectId, SessionUpdate.Read(item));
                    return true;

                case EnvelopeItemTypes.CheckIn:
                    return checkIns.Record(projectId, CheckInUpdate.Read(item));

                case EnvelopeItemTypes.ClientReport:
                    foreach (var (reason, count) in ClientReport.ReadLostEvents(item))
                        losses.Record(projectId, reason, count);
                    return true;

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private EnvelopeReceipt ReceiveEvent(int projectId, string rawEnvelope, DateTime receivedAt)
    {
        if (!rateLimiter.TryAcquire(projectId, projectConfig.RateLimitMaxEventsPerWindow(projectId)))
        {
            losses.Record(projectId, IngestionLossReason.RateLimited);
            return EnvelopeReceipt.RateLimited;
        }

        if (eventIngestion.TryEnqueue(new IngestionJobItem(projectId, rawEnvelope, receivedAt)))
            return EnvelopeReceipt.Accepted;

        losses.Record(projectId, IngestionLossReason.QueueFull);
        return EnvelopeReceipt.QueueFull;
    }

    private static string WriteEvents(ReadOnlyMemory<byte> header, List<EnvelopeItem> events, EventScrubber scrubber, bool hasMinidump)
    {
        var text = new StringBuilder(ToStorable(header)).Append('\n');
        foreach (var item in events)
        {
            string payload = scrubber.ScrubEvent(ToStorable(item.Payload));
            if (hasMinidump) payload = MinidumpEvent.Mark(payload);
            text.Append($$"""{"type":"{{EnvelopeItemTypes.Event}}","length":{{Encoding.UTF8.GetByteCount(payload)}}}""")
                .Append('\n').Append(payload).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Decodes text without zero bytes, as PostgreSQL refuses them.</summary>
    private static string ToStorable(ReadOnlyMemory<byte> bytes) => Encoding.UTF8.GetString(bytes.Span).Replace("\0", "");
}
