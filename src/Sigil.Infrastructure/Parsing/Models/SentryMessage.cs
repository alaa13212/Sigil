using System.Text.Json.Serialization;

namespace Sigil.Infrastructure.Parsing.Models;

[Serializable]
[JsonConverter(typeof(SentryMessageConverter))]
internal class SentryMessage
{
    public string? Message { get; set; }

    public string? Formatted { get; set; }

    public List<string>? Params { get; set; }
}