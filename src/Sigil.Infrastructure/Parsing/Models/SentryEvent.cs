using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sigil.Infrastructure.Parsing.Models;

[Serializable]
internal class SentryEvent
{
    public string? EventId { get; set; }

    [JsonConverter(typeof(SentryTimestampConverter))]
    public DateTime? Timestamp { get; set; }

    public string? Platform { get; set; }

    public string? Logger { get; set; }

    public string? Level { get; set; }

    public string? Transaction { get; set; }

    public string? ServerName { get; set; }

    public string? Release { get; set; }

    public string? Environment { get; set; }

    public SentryMessage? Message { get; set; }
    
    [JsonPropertyName("logentry")]
    public SentryMessage? LogEntry { get; set; }

    public SentryExceptionData? Exception { get; set; }
    public SentryThreadData? Threads { get; set; }

    public SentryStacktrace? Stacktrace { get; set; }

    public SentryUser? User { get; set; }

    public Dictionary<string, string>? Tags { get; set; }

    public Dictionary<string, JsonElement>? Extra { get; set; }

    public Dictionary<string, JsonElement>? Contexts { get; set; }

    public SentryBreadcrumbs? Breadcrumbs { get; set; }

    public List<string>? Fingerprint { get; set; }

    public SentrySdkInfo? Sdk { get; set; }

    // The request is left out on purpose: SDKs send it in several shapes, and EventPayloadReader reads it for display
}