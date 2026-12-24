using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sigil.Infrastructure.Parsing.Models;

[Serializable]
internal class SentryBreadcrumb
{
    [JsonConverter(typeof(SentryTimestampConverter))]
    public DateTime? Timestamp { get; set; }

    public string? Message { get; set; }

    public string? Category { get; set; }

    public Dictionary<string, JsonElement>? Data { get; set; }

    public string? Level { get; set; }

    public string? Type { get; set; }
}