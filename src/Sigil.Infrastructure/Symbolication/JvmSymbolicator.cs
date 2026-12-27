using System.Text.Json.Nodes;
using Sigil.Domain.Ingestion;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Restores the names that ProGuard or R8 replaced in an Android app.</summary>
internal class JvmSymbolicator(SymbolicatorClient symbolicator) : IStackTraceSymbolicator
{
    private static readonly string[] SentFields = ["function", "filename", "module", "abs_path", "lineno", "signature"];
    private static readonly string[] CopiedFields = ["function", "filename", "module", "abs_path", "lineno"];

    public async Task<IReadOnlyList<MissingSymbol>> SymbolicateAsync(int projectId, EventTraces traces, CancellationToken ct)
    {
        if (!symbolicator.IsEnabled) return [];

        var mappings = traces.Images
            .Where(i => EventTraces.Text(i, "type") == "proguard")
            .Select(i => EventTraces.Text(i, "uuid") ?? EventTraces.Text(i, "debug_id"))
            .Where(id => Guid.TryParse(id, out _)).Distinct().ToList();
        if (mappings.Count == 0) return [];

        var all = traces.All().Select(t => (t.Holder, t.Frames, Named: t.Frames.Where(IsJvm).ToList())).ToList();
        var exceptions = traces.Holders.Where(h => ExceptionOf(h) is not null).ToList();
        var answer = await symbolicator.SymbolicateAsync(projectId, "symbolicate-jvm", new JsonObject
        {
            ["platform"] = "java",
            ["exceptions"] = new JsonArray([.. exceptions.Select(ExceptionOf)]),
            ["stacktraces"] = new JsonArray([.. all.Select(JsonNode (t) => new JsonObject { ["exception"] = ExceptionOf(t.Holder), ["frames"] = new JsonArray([.. t.Named.Select(ToRequest)]) })]),
            ["modules"] = new JsonArray([.. mappings.Select(JsonNode (id) => new JsonObject { ["type"] = "proguard", ["uuid"] = id })]),
            ["classes"] = new JsonArray(),
            ["options"] = new JsonObject { ["frame_order"] = "caller_first" },
        }, ct);

        var results = List(answer, "stacktraces");
        for (int i = 0; i < Math.Min(all.Count, results.Count); i++)
            Merge(traces, all[i].Holder, all[i].Frames, all[i].Named, List(results[i], "frames"));

        var types = List(answer, "exceptions");
        for (int i = 0; i < Math.Min(exceptions.Count, types.Count); i++)
            traces.Rename(exceptions[i], EventTraces.Text(types[i], "type"), EventTraces.Text(types[i], "module"));

        return [.. List(answer, "errors").Select(e => new MissingSymbol("mapping.txt", EventTraces.Text(e, "uuid") ?? "", SymbolKind.ProguardMapping))];
    }

    private static void Merge(EventTraces traces, JsonObject holder, List<JsonObject> frames, List<JsonObject> named, List<JsonObject> results)
    {
        var found = results.ToLookup(f => EventTraces.Number(f, "index"));
        var merged = new List<JsonObject>();
        foreach (var frame in frames)
        {
            int index = named.IndexOf(frame);
            if (index < 0 || !found.Contains(index)) merged.Add(frame);
            else merged.AddRange(found[index].Select(f => Apply((JsonObject)frame.DeepClone(), f)));
        }

        if (merged.Count != frames.Count || merged.Zip(frames).Any(p => !JsonNode.DeepEquals(p.First, p.Second)))
            traces.Replace(holder, merged);
    }

    private static JsonObject Apply(JsonObject frame, JsonObject found)
    {
        foreach (string field in CopiedFields)
        {
            if (found[field] is { } value) frame[field] = value.DeepClone();
        }

        return frame;
    }

    private static bool IsJvm(JsonObject frame) =>
        EventTraces.Text(frame, "function") is not null && EventTraces.Text(frame, "module") is not null && frame["instruction_addr"] is null;

    private static JsonNode ToRequest(JsonObject frame, int index)
    {
        var request = new JsonObject { ["index"] = index };
        foreach (string field in SentFields)
        {
            if (frame[field] is { } value) request[field] = value.DeepClone();
        }

        // Native methods have the line -2
        if (EventTraces.Number(frame, "lineno") is < 0) request.Remove("lineno");
        return request;
    }

    private static JsonObject? ExceptionOf(JsonObject holder) =>
        EventTraces.Text(holder, "type") is { } type && EventTraces.Text(holder, "module") is { } module ? new JsonObject { ["type"] = type, ["module"] = module } : null;

    private static List<JsonObject> List(JsonObject node, string name) => [.. (node[name] as JsonArray ?? []).OfType<JsonObject>()];
}
