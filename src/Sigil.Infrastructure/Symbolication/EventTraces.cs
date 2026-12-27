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
    private static readonly string[] NameFields = ["type", "module"];
    private static readonly string[] KnownFields = ["function", "lineno", "context_line"];

    /// <summary>Marks an event whose stack trace is in a file with the memory of the process.</summary>
    public const string MinidumpMechanism = "minidump";

    private readonly List<JsonObject> _holders;

    /// <summary>What was readable when the event was processed before.</summary>
    private readonly List<(JsonObject Holder, string Field, JsonNode Value)> _earlier = [];

    public EventTraces(JsonObject @event)
    {
        Event = @event;
        _holders = [.. Values(@event, "exception"), .. Values(@event, "threads")];
        foreach (var holder in _holders.Where(h => h[Original] is JsonObject))
        {
            var original = holder[Original];
            if (holder[Readable] is { } readable) _earlier.Add((holder, Readable, readable));
            holder.Remove(Original);
            holder[Readable] = original;
            Changed = true;
        }

        foreach (var holder in _holders)
        {
            foreach (string field in NameFields.Where(f => holder["raw_" + f] is not null))
            {
                if (holder[field] is { } readable) _earlier.Add((holder, field, readable));
                holder[field] = holder["raw_" + field]!.DeepClone();
                holder.Remove("raw_" + field);
                Changed = true;
            }
        }

        Images = @event["debug_meta"] is JsonObject meta && meta["images"] is JsonArray images ? [.. images.OfType<JsonObject>()] : [];
    }

    public JsonObject Event { get; }

    public DateTime? ReceivedAt { get; init; }

    /// <summary>Exceptions and threads.</summary>
    public IReadOnlyList<JsonObject> Holders => _holders;

    public bool IsMinidump => _holders.Exists(h => h["mechanism"] is JsonObject mechanism && Text(mechanism, "type") == MinidumpMechanism);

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

    /// <summary>Gives a stack trace other frames.</summary>
    public void Replace(JsonObject holder, IEnumerable<JsonObject> frames)
    {
        KeepOriginal(holder);
        holder[Readable]!["frames"] = new JsonArray([.. frames.Select(f => f.Parent is null ? f : f.DeepClone())]);
    }

    /// <summary>Gives an exception its real name.</summary>
    public void Rename(JsonObject holder, string? type, string? module)
    {
        foreach (var (field, value) in NameFields.Zip([type, module]))
        {
            if (value is null || value == Text(holder, field)) continue;

            holder["raw_" + field] = holder[field]?.DeepClone();
            holder[field] = value;
            Changed = true;
        }
    }

    /// <summary>
    /// Puts back what was readable before and is less so now, because a file was deleted since or Symbolicator does not answer.
    /// </summary>
    /// <param name="filesAreMissing">Whether files were not found, so a stack trace can be readable only in part.</param>
    public void KeepReadable(bool filesAreMissing)
    {
        foreach (var (holder, field, value) in _earlier)
        {
            if (holder["raw_" + field] is null)
                holder["raw_" + field] = holder[field]?.DeepClone();
            else if (!filesAreMissing || field != Readable || Readability(value) <= Readability(holder[field]))
                continue;

            holder[field] = value;
        }
    }

    /// <summary>Counts what is known about the frames of a stack trace, to compare two versions of it.</summary>
    public static int Readability(JsonNode? stackTrace) =>
        stackTrace is JsonObject trace && trace["frames"] is JsonArray frames
            ? frames.OfType<JsonObject>().Sum(f => KnownFields.Count(name => f[name] is not null))
            : 0;

    /// <summary>Tells that something else than a stack trace was changed.</summary>
    public void MarkChanged() => Changed = true;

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
