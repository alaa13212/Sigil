using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace Sigil.Application.Services;

/// <summary>
/// Turns the body of an envelope request into text the database can hold. An envelope may carry binary items such as
/// screenshots, and PostgreSQL refuses text with a zero byte.
/// </summary>
public static class EnvelopeText
{
    private const string EventType = "event";

    /// <summary>
    /// Decodes an envelope. A binary item keeps its header but loses its content, so the items around it can still be
    /// read. Everything else is returned as it was sent.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> body)
    {
        if (body.StartsWith(Encoding.UTF8.Preamble))
            body = body[Encoding.UTF8.Preamble.Length..];

        if (IsStorable(body))
            return Encoding.UTF8.GetString(body);

        // An envelope that cannot be split into items is kept as far as possible, for the digestion to report
        return WithoutBinaryItems(body) ?? ToStorable(body);
    }

    private static string? WithoutBinaryItems(ReadOnlySpan<byte> body)
    {
        var result = new StringBuilder();
        result.Append(ToStorable(TakeLine(ref body))).Append('\n');

        while (!body.IsEmpty)
        {
            var headerLine = TakeLine(ref body);
            if (ReadHeader(headerLine) is not { } header) return null;

            ReadOnlySpan<byte> payload;
            if (header.TryGetValue("length", out var declared))
            {
                if (declared.ValueKind != JsonValueKind.Number || !declared.TryGetInt32(out int length)
                    || length < 0 || length > body.Length)
                    return null;

                payload = body[..length];
                body = body[length..];
                if (!TakeLine(ref body).IsEmpty) return null;
            }
            else
            {
                payload = TakeLine(ref body);
            }

            if (IsStorable(payload))
            {
                result.Append(Encoding.UTF8.GetString(headerLine)).Append('\n')
                    .Append(Encoding.UTF8.GetString(payload)).Append('\n');
                continue;
            }

            bool isEvent = header.TryGetValue("type", out var type) && type.ValueKind == JsonValueKind.String && type.ValueEquals(EventType);
            string text = isEvent ? ToStorable(payload) : string.Empty;

            header["length"] = JsonSerializer.SerializeToElement(Encoding.UTF8.GetByteCount(text));
            result.Append(JsonSerializer.Serialize(header)).Append('\n').Append(text).Append('\n');
        }

        return result.ToString();
    }

    private static bool IsStorable(ReadOnlySpan<byte> bytes) => !bytes.Contains((byte)0) && Utf8.IsValid(bytes);

    private static string ToStorable(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes).Replace("\0", "");

    /// <summary>Takes the next line off the start, without its line break.</summary>
    private static ReadOnlySpan<byte> TakeLine(scoped ref ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)'\n');
        var line = end < 0 ? bytes : bytes[..end];
        bytes = end < 0 ? [] : bytes[(end + 1)..];
        return line.EndsWith("\r"u8) ? line[..^1] : line;
    }

    private static Dictionary<string, JsonElement>? ReadHeader(ReadOnlySpan<byte> line)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(line);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
