using System.Text.Json.Nodes;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>
/// The stack traces of an event as the SDK sent them. A trace that becomes readable keeps its original next to it, as
/// <c>raw_stacktrace</c>, so the event can be processed again when more files were uploaded.
/// </summary>
internal sealed class EventTraces
{
    private const string Readable = "stacktrace";
    private const string Original = "raw_stacktrace";

    private readonly List<JsonObject> _holders;

    public EventTraces(JsonObject @event)
    {
        Event = @event;
        _holders = [.. Values(@event, "exception"), .. Values(@event, "threads")];
        foreach (var holder in _holders.Where(h => h[Original] is JsonObject))
        {
            var original = holder[Original];
            holder.Remove(Original);
            holder[Readable] = original;
            Changed = true;
        }

        Images = @event["debug_meta"] is JsonObject meta && meta["images"] is JsonArray images ? [.. images.OfType<JsonObject>()] : [];
    }

    public JsonObject Event { get; }

    /// <summary>Files the app had loaded, with the ids of their builds.</summary>
    public IReadOnlyList<JsonObject> Images { get; }

    /// <summary>Whether the event is different from what was read.</summary>
    public bool Changed { get; private set; }

    /// <summary>Frames of each stack trace, the innermost last.</summary>
    public IEnumerable<(JsonObject Holder, List<JsonObject> Frames)> All() =>
        from holder in _holders
        where holder[Readable] is JsonObject trace && trace["frames"] is JsonArray
        select (holder, FramesOf(holder));

    /// <summary>Has to be called before the frames of a stack trace are changed.</summary>
    public void KeepOriginal(JsonObject holder)
    {
        holder[Original] ??= holder[Readable]!.DeepClone();
        Changed = true;
    }

    public static string? Text(JsonObject node, string name) => node[name] is JsonValue value && value.TryGetValue(out string? text) && text.Length > 0 ? text : null;

    public static int? Number(JsonObject node, string name) => node[name] is JsonValue value && value.TryGetValue(out int number) ? number : null;

    private static List<JsonObject> FramesOf(JsonObject holder) => [.. holder[Readable]!["frames"]!.AsArray().OfType<JsonObject>()];

    /// <summary>SDKs send a list, an object with a list, or just one object.</summary>
    private static IEnumerable<JsonObject> Values(JsonObject @event, string name) => @event[name] switch
    {
        JsonArray list => list.OfType<JsonObject>(),
        JsonObject holder when holder["values"] is JsonArray list => list.OfType<JsonObject>(),
        JsonObject single => [single],
        _ => [],
    };
}
