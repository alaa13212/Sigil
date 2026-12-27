using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Reads what happened out of the memory of a crashed process, which some native SDKs send instead of a stack trace.</summary>
internal class MinidumpSymbolicator(SymbolicatorClient symbolicator, SigilDbContext dbContext, IFileStorage storage, IDateTime dateTime) : IStackTraceSymbolicator
{
    /// <summary>
    /// The file arrives with the event but takes its own way to the storage. Counted from the arrival, so that many crashes
    /// whose files were refused do not hold up the others.
    /// </summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    public async Task<IReadOnlyList<MissingSymbol>> SymbolicateAsync(int projectId, EventTraces traces, CancellationToken ct)
    {
        if (!symbolicator.IsEnabled || !traces.IsMinidump || EventTraces.Text(traces.Event, "event_id") is not { } eventId) return [];
        if (await FindAsync(projectId, SentryEventId.Normalize(eventId), (traces.ReceivedAt ?? dateTime.UtcNow) + MaxWait, ct) is not { } minidump) return [];

        var answer = await symbolicator.ReadMinidumpAsync(projectId, minidump, ct);
        var threads = (answer["stacktraces"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (threads.Count == 0) return [];

        var crashed = threads.Find(t => t["is_requesting"] is JsonValue value && value.TryGetValue(out bool requesting) && requesting);
        var (reason, address) = SplitReason(EventTraces.Text(answer, "crash_reason"));
        if (EventTraces.Text(answer, "assertion") is { } assertion) reason = assertion;
        var exception = new JsonObject
        {
            ["type"] = reason,
            ["value"] = EventTraces.Text(answer, "crash_details") ?? $"Fatal error: {reason}",
            ["mechanism"] = new JsonObject { ["type"] = EventTraces.MinidumpMechanism, ["handled"] = false },
        };
        if (crashed is not null)
        {
            exception["thread_id"] = crashed["thread_id"]?.DeepClone();
            exception["stacktrace"] = ToStackTrace(crashed);
        }

        // A file that was there the last time may be deleted by now
        var missing = NativeFrames.MissingOf(answer);
        if (missing.Count > 0 && traces.Holders.Any(h => EventTraces.Readability(h["stacktrace"]) > EventTraces.Readability(exception["stacktrace"]) && IsCrash(h))) return missing;

        traces.Event["exception"] = new JsonObject { ["values"] = new JsonArray(exception) };
        traces.Event["threads"] = new JsonObject { ["values"] = new JsonArray([.. threads.Where(t => t != crashed).Select(ToThread)]) };
        traces.Event["debug_meta"] = new JsonObject { ["images"] = answer["modules"]?.DeepClone() ?? new JsonArray() };
        if (address is not null)
        {
            if (traces.Event["extra"] is not JsonObject extra) traces.Event["extra"] = extra = [];
            extra["crash_address"] ??= address;
        }

        AddContexts(traces.Event, answer["system_info"] as JsonObject);
        traces.MarkChanged();
        return missing;
    }

    private static bool IsCrash(JsonObject holder) =>
        holder["mechanism"] is JsonObject mechanism && EventTraces.Text(mechanism, "type") == EventTraces.MinidumpMechanism;

    private async Task<byte[]?> FindAsync(int projectId, string eventId, DateTime deadline, CancellationToken ct)
    {
        while (true)
        {
            string? key = await dbContext.EventAttachments
                .Where(a => a.ProjectId == projectId && a.EventId == eventId && a.Kind == AttachmentKind.Minidump)
                .Select(a => a.StorageKey).FirstOrDefaultAsync(ct);
            if (key is not null && await storage.OpenAsync(key, ct) is { } file)
            {
                await using (file)
                {
                    using var content = new MemoryStream();
                    await file.CopyToAsync(content, ct);
                    return content.ToArray();
                }
            }

            if (dateTime.UtcNow >= deadline) return null;
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    /// <summary>The address goes its own way, as every crash of a wild pointer has another one.</summary>
    private static (string Reason, string? Address) SplitReason(string? text)
    {
        if (text is null) return ("Crash", null);

        int end = text.LastIndexOf(" / 0x", StringComparison.Ordinal);
        return end > 0 ? (text[..end], text[(end + 3)..]) : (text, null);
    }

    private static JsonNode ToThread(JsonObject thread) => new JsonObject
    {
        ["id"] = thread["thread_id"]?.DeepClone(),
        ["name"] = thread["thread_name"]?.DeepClone(),
        ["crashed"] = false,
        ["stacktrace"] = ToStackTrace(thread),
    };

    /// <summary>Symbolicator starts with the innermost frame, and events with the outermost.</summary>
    private static JsonObject ToStackTrace(JsonObject thread) => new()
    {
        ["frames"] = new JsonArray([.. (thread["frames"] as JsonArray ?? []).OfType<JsonObject>().Reverse().Select(JsonNode (f) => NativeFrames.Apply([], f))]),
        ["registers"] = thread["registers"]?.DeepClone(),
    };

    private static void AddContexts(JsonObject @event, JsonObject? system)
    {
        if (system is null) return;
        if (@event["contexts"] is not JsonObject contexts) @event["contexts"] = contexts = [];

        if (contexts["os"] is null && EventTraces.Text(system, "os_name") is { } name)
            contexts["os"] = new JsonObject { ["type"] = "os", ["name"] = name, ["version"] = system["os_version"]?.DeepClone(), ["build"] = system["os_build"]?.DeepClone() };
        if (contexts["device"] is null && EventTraces.Text(system, "cpu_arch") is { } arch)
            contexts["device"] = new JsonObject { ["type"] = "device", ["arch"] = arch };
    }
}
