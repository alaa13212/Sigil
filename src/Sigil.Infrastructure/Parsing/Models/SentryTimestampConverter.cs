using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sigil.Infrastructure.Parsing.Models;

/// <summary>
/// Reads a Sentry timestamp, which is an RFC 3339 string or a Unix time in seconds.
/// Anything else is read as no timestamp, so that it does not discard the event around it.
/// </summary>
internal sealed class SentryTimestampConverter : JsonConverter<DateTime?>
{
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        return Parse(value.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteStringValue(value.Value);
    }

    /// <summary>The timestamp in UTC, or null when the value is not one.</summary>
    public static DateTime? Parse(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetDouble(out var seconds) => FromUnixSeconds(seconds),
        JsonValueKind.String => ParseText(value.GetString()!),
        _ => null,
    };

    private static DateTime? ParseText(string text)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            return FromUnixSeconds(seconds);

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp)
            ? timestamp
            : null;
    }

    private static DateTime? FromUnixSeconds(double seconds)
    {
        // The range of DateTimeOffset.FromUnixTimeSeconds
        if (seconds is not (>= -62_135_596_800 and <= 253_402_300_799)) return null;

        // A double holds microseconds at most for a time of this size
        return DateTime.UnixEpoch.AddTicks((long)Math.Round(seconds * 1_000_000) * TimeSpan.TicksPerMicrosecond);
    }
}
