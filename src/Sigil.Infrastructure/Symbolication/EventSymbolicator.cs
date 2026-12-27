using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Sigil.Domain.Ingestion;

namespace Sigil.Infrastructure.Symbolication;

/// <param name="Json">The event with readable stack traces.</param>
internal sealed record SymbolicatedEvent(string Json, List<MissingSymbol> Missing);

/// <summary>Makes the stack traces of an event readable with the files its build uploaded, before anything else looks at them.</summary>
internal class EventSymbolicator(IEnumerable<IStackTraceSymbolicator> symbolicators, ILogger<EventSymbolicator> logger)
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<SymbolicatedEvent> SymbolicateAsync(int projectId, string json, DateTime? receivedAt = null, CancellationToken ct = default)
    {
        // Few events have ids of their build, and reading all others twice would be slow
        if (!json.Contains("\"debug_meta\"", StringComparison.Ordinal) && !json.Contains($"\"{EventTraces.MinidumpMechanism}\"", StringComparison.Ordinal)) return new SymbolicatedEvent(json, []);

        EventTraces traces;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject @event) return new SymbolicatedEvent(json, []);
            traces = new EventTraces(@event) { ReceivedAt = receivedAt };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // An object with the same key twice, which the rest of the parsing accepts
            logger.LogWarning(ex, "The stack traces of an event of project {ProjectId} cannot be read.", projectId);
            return new SymbolicatedEvent(json, []);
        }

        var missing = new List<MissingSymbol>();
        foreach (var symbolicator in symbolicators)
        {
            try
            {
                missing.AddRange(await symbolicator.SymbolicateAsync(projectId, traces, ct));
            }
            catch (SymbolicatorUnavailableException)
            {
                missing.Add(new MissingSymbol("Symbolicator", "", SymbolKind.Service));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // An event with an unreadable stack trace is better than none
                logger.LogError(ex, "The stack traces of an event of project {ProjectId} stay as they are.", projectId);
            }
        }

        traces.KeepReadable(missing.Count > 0);
        return new SymbolicatedEvent(traces.Changed ? traces.Event.ToJsonString(Compact) : json, [.. missing.Distinct()]);
    }
}
