using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sigil.Infrastructure.Parsing.Models;

/// <summary>Reads a message that is sent as plain text, or as an object with the text, its template and the parameters.</summary>
internal sealed class SentryMessageConverter : JsonConverter<SentryMessage>
{
    public override SentryMessage? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var value = document.RootElement;

        return value.ValueKind switch
        {
            JsonValueKind.String => new SentryMessage { Formatted = value.GetString() },
            JsonValueKind.Object => new SentryMessage
            {
                Message = Text(value, "message"),
                Formatted = Text(value, "formatted"),
                Params = value.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Array
                    ? parameters.EnumerateArray().Select(p => p.ToString()).ToList()
                    : null,
            },
            _ => null,
        };
    }

    public override void Write(Utf8JsonWriter writer, SentryMessage value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("message", value.Message);
        writer.WriteString("formatted", value.Formatted);
        if (value.Params is not null)
        {
            writer.WritePropertyName("params");
            JsonSerializer.Serialize(writer, value.Params, options);
        }
        writer.WriteEndObject();
    }

    private static string? Text(JsonElement message, string property) =>
        message.TryGetProperty(property, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
}
