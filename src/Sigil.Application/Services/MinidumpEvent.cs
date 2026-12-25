using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sigil.Application.Services;

/// <summary>
/// An event about a crash whose stack trace is in a file with the memory of the process. The event only says so when it
/// is received, as reading the file takes long.
/// </summary>
public static class MinidumpEvent
{
    /// <summary>What SDKs call such a file in the header of an item.</summary>
    public const string AttachmentType = "event.minidump";

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Whether an item is a file with the memory of a crashed process.</summary>
    public static bool IsMinidump(EnvelopeItem item) => item is { Type: EnvelopeItemTypes.Attachment, AttachmentType: AttachmentType };

    /// <summary>Makes an event for a file that came without one.</summary>
    public static string Create(string eventId, DateTime receivedAt) =>
        Mark(new JsonObject { ["event_id"] = eventId, ["timestamp"] = receivedAt }.ToJsonString(Compact));

    /// <summary>Notes in an event that its stack trace is in a file.</summary>
    public static string Mark(string eventJson)
    {
        try
        {
            if (JsonNode.Parse(eventJson) is not JsonObject @event) return eventJson;

            @event["platform"] ??= "native";
            @event["level"] = "fatal";
            @event["exception"] = new JsonObject
            {
                ["values"] = new JsonArray(new JsonObject
                {
                    ["type"] = "Minidump",
                    ["value"] = "Native crash",
                    ["mechanism"] = new JsonObject { ["type"] = "minidump", ["handled"] = false },
                }),
            };
            return @event.ToJsonString(Compact);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // The digestion reports what is wrong with the event
            return eventJson;
        }
    }
}
