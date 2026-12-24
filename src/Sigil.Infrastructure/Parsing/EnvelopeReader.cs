using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Sigil.Infrastructure.Parsing;

/// <summary>Steps through the lines and items of a stored envelope.</summary>
internal static class EnvelopeReader
{
    /// <summary>Reads the next line and moves the position past it.</summary>
    public static bool TryReadLine(string envelope, ref int position, [NotNullWhen(true)] out string? line)
    {
        if (position >= envelope.Length)
        {
            line = null;
            return false;
        }

        int end = envelope.IndexOf('\n', position);
        if (end < 0)
        {
            line = envelope[position..];
            position = envelope.Length;
            return true;
        }

        int lineEnd = end > position && envelope[end - 1] == '\r' ? end - 1 : end;
        line = envelope[position..lineEnd];
        position = end + 1;
        return true;
    }

    /// <summary>Reads the item type and the optional payload length from an item header.</summary>
    public static bool TryReadItemHeader(string itemHeaderLine, out string type, out int? length)
    {
        type = string.Empty;
        length = null;

        try
        {
            using var document = JsonDocument.Parse(itemHeaderLine);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            if (!document.RootElement.TryGetProperty("type", out JsonElement typeElement))
                return false;

            if (typeElement.ValueKind != JsonValueKind.String)
                return false;

            type = typeElement.GetString() ?? string.Empty;

            if (document.RootElement.TryGetProperty("length", out JsonElement lengthElement))
            {
                if (lengthElement.ValueKind != JsonValueKind.Number || !lengthElement.TryGetInt32(out int parsedLength))
                    return false;

                if (parsedLength < 0)
                    return false;

                length = parsedLength;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Moves the position past the payload of an item.</summary>
    public static bool TrySkipPayload(string envelope, ref int position, int? length)
    {
        if (length is null)
            return TryReadLine(envelope, ref position, out _);

        int end = position;
        int bytes = 0;

        while (end < envelope.Length && bytes < length.Value)
        {
            bytes += Utf8Size(envelope, end);
            end++;
        }

        if (bytes != length.Value)
            return false;

        // The payload is followed by a line break or the end of the envelope, otherwise the length is wrong.
        if (end < envelope.Length && envelope[end] == '\r')
            end++;

        if (end < envelope.Length && envelope[end++] != '\n')
            return false;

        position = end;
        return true;
    }

    /// <summary>Number of UTF-8 bytes the character at the position occupies.</summary>
    private static int Utf8Size(string text, int position)
    {
        char current = text[position];

        if (char.IsHighSurrogate(current) && position + 1 < text.Length && char.IsLowSurrogate(text[position + 1]))
            return 4;

        if (current < 0x80)
            return 1;

        if (current < 0x800)
            return 2;

        return 3;
    }
}
