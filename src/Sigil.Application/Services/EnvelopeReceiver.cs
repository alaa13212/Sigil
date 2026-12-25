using System.Text;
using System.Text.Json;
using Sigil.Application.Interfaces;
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
/// added to the totals of their release, and items Sigil has no use for are counted and dropped. Only events take a share
/// of the event limit.
/// </summary>
public class EnvelopeReceiver(
    IEventIngestionWorker eventIngestion,
    IRateLimiter rateLimiter,
    IProjectConfigService projectConfig,
    ISigilMetrics metrics,
    IIngestionLossRecorder losses,
    ISessionRecorder sessions,
    IDateTime dateTime)
{
    public EnvelopeReceipt Receive(int projectId, ReadOnlyMemory<byte> body)
    {
        Envelope envelope;
        try
        {
            envelope = Envelope.Read(body);
        }
        catch (JsonException)
        {
            // It may hold an event, so it is kept for the digestion to report
            return ReceiveEvent(projectId, ToStorable(body));
        }

        foreach (var item in envelope.Items.Where(i => i.Type != EnvelopeItemTypes.Event))
        {
            if (!TryRecordSessions(projectId, item))
                metrics.RecordEnvelopeItemDiscarded(item.Type);
        }

        var events = envelope.Items.Where(i => i.Type == EnvelopeItemTypes.Event).ToList();
        return events.Count == 0 ? EnvelopeReceipt.Accepted : ReceiveEvent(projectId, WriteEvents(envelope.Header, events));
    }

    private bool TryRecordSessions(int projectId, EnvelopeItem item)
    {
        if (item.Type is not (EnvelopeItemTypes.Session or EnvelopeItemTypes.Sessions)) return false;

        try
        {
            sessions.Record(projectId, SessionUpdate.Read(item));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private EnvelopeReceipt ReceiveEvent(int projectId, string rawEnvelope)
    {
        if (!rateLimiter.TryAcquire(projectId, projectConfig.RateLimitMaxEventsPerWindow(projectId)))
        {
            losses.Record(projectId, IngestionLossReason.RateLimited);
            return EnvelopeReceipt.RateLimited;
        }

        if (eventIngestion.TryEnqueue(new IngestionJobItem(projectId, rawEnvelope, dateTime.UtcNow)))
            return EnvelopeReceipt.Accepted;

        losses.Record(projectId, IngestionLossReason.QueueFull);
        return EnvelopeReceipt.QueueFull;
    }

    private static string WriteEvents(ReadOnlyMemory<byte> header, List<EnvelopeItem> events)
    {
        var text = new StringBuilder(ToStorable(header)).Append('\n');
        foreach (var item in events)
        {
            string payload = ToStorable(item.Payload);
            text.Append($$"""{"type":"{{EnvelopeItemTypes.Event}}","length":{{Encoding.UTF8.GetByteCount(payload)}}}""")
                .Append('\n').Append(payload).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Decodes text without zero bytes, as PostgreSQL refuses them.</summary>
    private static string ToStorable(ReadOnlyMemory<byte> bytes) => Encoding.UTF8.GetString(bytes.Span).Replace("\0", "");
}
