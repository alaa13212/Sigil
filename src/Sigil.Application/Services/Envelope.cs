using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sigil.Application.Services;

/// <summary>One item of an envelope. The payload may be binary.</summary>
public sealed record EnvelopeItem(string Type, ReadOnlyMemory<byte> Payload)
{
    /// <summary>Name of an attached file, as the application chose it.</summary>
    public string? FileName { get; init; }

    public string? ContentType { get; init; }

    /// <summary>What an attached file is, such as <c>event.view_hierarchy</c>. Empty for most.</summary>
    public string? AttachmentType { get; init; }
}

/// <summary>What a Sentry SDK sends in one request: a header line, and items that each have a header line and a payload.</summary>
public sealed record Envelope(ReadOnlyMemory<byte> Header, IReadOnlyList<EnvelopeItem> Items)
{
    /// <summary>Splits an envelope into its items.</summary>
    /// <exception cref="JsonException">The envelope cannot be split into items.</exception>
    public static Envelope Read(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Span.StartsWith(Encoding.UTF8.Preamble))
            bytes = bytes[Encoding.UTF8.Preamble.Length..];

        var header = TakeLine(ref bytes);
        using (var document = JsonDocument.Parse(header))
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("The envelope header is not an object.");
        }

        List<EnvelopeItem> items = [];
        while (!bytes.IsEmpty)
        {
            var headerLine = TakeLine(ref bytes);
            if (headerLine.IsEmpty) continue;

            var itemHeader = JsonSerializer.Deserialize<ItemHeader>(headerLine.Span, JsonSerializerOptions.Web)
                             ?? throw new JsonException("An item header is not an object.");
            items.Add(new EnvelopeItem(EnvelopeItemTypes.Normalize(itemHeader.Type), TakePayload(ref bytes, itemHeader.Length))
            {
                FileName = itemHeader.FileName,
                ContentType = itemHeader.ContentType,
                AttachmentType = itemHeader.AttachmentType,
            });
        }

        return new Envelope(header, items);
    }

    /// <summary>Id of the event the items belong to, if the header names one.</summary>
    public string? ReadEventId()
    {
        using var document = JsonDocument.Parse(Header);
        return document.RootElement.Text("event_id") is { } id ? SentryEventId.Normalize(id) : null;
    }

    /// <summary>Takes a payload by its declared length, or as one line when it has none or a wrong one.</summary>
    private static ReadOnlyMemory<byte> TakePayload(ref ReadOnlyMemory<byte> bytes, int? length)
    {
        if (length is >= 0 && length <= bytes.Length)
        {
            // A line break or the end of the envelope follows the payload, otherwise the length is wrong
            var rest = bytes[length.Value..];
            if (TakeLine(ref rest).IsEmpty)
            {
                var payload = bytes[..length.Value];
                bytes = rest;
                return payload;
            }
        }

        return TakeLine(ref bytes);
    }

    /// <summary>Takes the next line off the start, without its line break.</summary>
    private static ReadOnlyMemory<byte> TakeLine(ref ReadOnlyMemory<byte> bytes)
    {
        int end = bytes.Span.IndexOf((byte)'\n');
        var line = end < 0 ? bytes : bytes[..end];
        bytes = end < 0 ? default : bytes[(end + 1)..];
        return line.Span.EndsWith("\r"u8) ? line[..^1] : line;
    }

    private sealed record ItemHeader(
        string? Type,
        int? Length,
        [property: JsonPropertyName("filename")] string? FileName,
        [property: JsonPropertyName("content_type")] string? ContentType,
        [property: JsonPropertyName("attachment_type")] string? AttachmentType);
}
