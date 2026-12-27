using System.Text.Json.Nodes;
using Sigil.Domain.Ingestion;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Finds functions and lines for addresses in machine code: iOS, Android, Linux, Windows, and Unity with IL2CPP.</summary>
internal class NativeSymbolicator(SymbolicatorClient symbolicator) : IStackTraceSymbolicator
{
    private const string Address = "instruction_addr";

    private static readonly string[] SentFields = [Address, "addr_mode", "platform", "package", "function", "symbol", "adjust_instruction_addr", "function_id"];

    public async Task<IReadOnlyList<MissingSymbol>> SymbolicateAsync(int projectId, EventTraces traces, CancellationToken ct)
    {
        if (!symbolicator.IsEnabled || !traces.Images.Any(NativeFrames.IsNative) || traces.IsMinidump) return [];

        var native = traces.All().Where(t => t.Frames.Any(f => f[Address] is not null)).ToList();
        if (native.Count == 0) return [];

        // Frames without an address stay as they are, so they are not sent. The innermost goes first, as the answer counts from there.
        var sent = native.Select(t => (t.Holder, t.Frames, Addressed: t.Frames.Where(f => f[Address] is not null).Reverse().ToList())).ToList();
        var request = new JsonObject
        {
            ["platform"] = EventTraces.Text(traces.Event, "platform") ?? "native",
            ["stacktraces"] = new JsonArray([.. sent.Select(t => ToRequest(t.Holder, t.Addressed))]),
            ["modules"] = new JsonArray([.. traces.Images.Where(NativeFrames.IsNative).Select(i => i.DeepClone())]),
            ["options"] = new JsonObject { ["frame_order"] = "callee_first" },
        };
        if (SignalOf(traces) is { } signal) request["signal"] = signal;

        var answer = await symbolicator.SymbolicateAsync(projectId, "symbolicate", request, ct);
        var results = (answer["stacktraces"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        for (int i = 0; i < Math.Min(sent.Count, results.Count); i++)
            Merge(traces, sent[i].Holder, sent[i].Frames, sent[i].Addressed, results[i]);

        return NativeFrames.MissingOf(answer);
    }

    private static JsonNode ToRequest(JsonObject holder, List<JsonObject> frames)
    {
        var trace = new JsonObject
        {
            ["frames"] = new JsonArray([.. frames.Select(JsonNode (f) => new JsonObject(SentFields.Where(n => f[n] is not null).Select(n => KeyValuePair.Create(n, f[n]!.DeepClone())!)))]),
        };
        if (holder["stacktrace"]!["registers"] is JsonObject registers) trace["registers"] = registers.DeepClone();
        if (holder["crashed"] is JsonValue crashed) trace["is_requesting"] = crashed.DeepClone();
        return trace;
    }

    /// <summary>One address can stand for several functions, as the compiler puts small ones into others.</summary>
    private static void Merge(EventTraces traces, JsonObject holder, List<JsonObject> frames, List<JsonObject> addressed, JsonObject result)
    {
        var found = (result["frames"] as JsonArray ?? []).OfType<JsonObject>().Reverse().ToLookup(f => EventTraces.Number(f, "original_index"));
        if (found.Count == 0) return;

        var merged = new List<JsonObject>();
        foreach (var frame in frames)
        {
            int index = addressed.IndexOf(frame);
            if (index < 0 || !found.Contains(index)) merged.Add(frame);
            else merged.AddRange(found[index].Select(f => NativeFrames.Apply((JsonObject)frame.DeepClone(), f)));
        }

        traces.Replace(holder, merged);
    }

    private static int? SignalOf(EventTraces traces) =>
        traces.All().Select(t => t.Holder["mechanism"] is JsonObject mechanism && mechanism["meta"] is JsonObject meta && meta["signal"] is JsonObject signal
            ? EventTraces.Number(signal, "number")
            : null).FirstOrDefault(s => s is not null);
}
