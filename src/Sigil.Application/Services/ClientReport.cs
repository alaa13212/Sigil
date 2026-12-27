using System.Text.Json;
using Sigil.Domain.Enums;

namespace Sigil.Application.Services;

/// <summary>Reads how many events an SDK dropped before it could send them, from a <c>client_report</c> item.</summary>
public static class ClientReport
{
    /// <summary>More than this in one report is not believable, and would hide what the other reports say.</summary>
    private const int MaxQuantity = 100_000;

    /// <summary>Counts the lost events by reason. Those the application leaves out on purpose are not lost.</summary>
    /// <exception cref="JsonException">The payload is not a client report.</exception>
    public static IReadOnlyDictionary<IngestionLossReason, int> ReadLostEvents(EnvelopeItem item)
    {
        using var document = JsonDocument.Parse(item.Payload);
        var lost = new Dictionary<IngestionLossReason, int>();
        if (document.RootElement.Property("discarded_events") is not { ValueKind: JsonValueKind.Array } discarded) return lost;

        foreach (var entry in discarded.EnumerateArray())
        {
            // The category covers errors and messages. "default" is what older SDKs call both
            if (entry.Text("category") is not ("error" or "default") || Reason(entry.Text("reason")) is not { } reason) continue;
            if (entry.Property("quantity") is not { ValueKind: JsonValueKind.Number } value || !value.TryGetInt64(out long quantity) || quantity <= 0) continue;

            lost[reason] = (int)Math.Min(MaxQuantity, lost.GetValueOrDefault(reason) + quantity);
        }

        return lost;
    }

    private static IngestionLossReason? Reason(string? reason) => reason switch
    {
        "ratelimit_backoff" => IngestionLossReason.SdkRateLimited,
        "network_error" or "send_error" => IngestionLossReason.SdkNotSent,
        "queue_overflow" or "cache_overflow" or "buffer_overflow" or "backpressure" => IngestionLossReason.SdkOverflow,
        "internal_sdk_error" or "too_big" => IngestionLossReason.SdkOther,
        _ => null, // before_send, event_processor, sample_rate and the like are settings of the application
    };
}
