using System.Text.Json;

namespace Sigil.Application.Services;

/// <summary>Reads JSON of an SDK that may lack anything, or hold it in another type.</summary>
internal static class SdkJson
{
    public static JsonElement Property(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    /// <summary>Reads text without zero characters, as PostgreSQL refuses them.</summary>
    public static string? Text(this JsonElement element, string name)
    {
        var value = element.Property(name);
        string? text = value.ValueKind switch
        {
            JsonValueKind.String => value.Decode().Replace("\0", "").Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public static string Decode(this JsonElement value)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException ex)
        {
            throw new JsonException("A text is not valid Unicode.", ex);
        }
    }
}
