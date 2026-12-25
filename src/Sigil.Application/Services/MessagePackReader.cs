using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sigil.Application.Services;

/// <summary>
/// Reads MessagePack as JSON. The native SDK writes what it knows about a crash in this format, next to the memory of the
/// process. Only what has a counterpart in JSON is supported.
/// </summary>
public static class MessagePackReader
{
    private const int MaxDepth = 32;

    /// <summary>Reads the values that follow each other in a file. One that was cut off, as the process died, ends the list.</summary>
    public static List<JsonNode?> ReadAll(ReadOnlySpan<byte> bytes)
    {
        var values = new List<JsonNode?>();
        try
        {
            while (!bytes.IsEmpty)
                values.Add(Read(ref bytes, 0));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException or OverflowException)
        {
            // What was read before is still good
        }

        return values;
    }

    private static JsonNode? Read(ref ReadOnlySpan<byte> bytes, int depth)
    {
        if (depth > MaxDepth) throw new JsonException("Nested too deeply.");

        byte type = Take(ref bytes, 1)[0];
        return type switch
        {
            <= 0x7F => type,
            <= 0x8F => ReadMap(ref bytes, type & 0x0F, depth),
            <= 0x9F => ReadArray(ref bytes, type & 0x0F, depth),
            <= 0xBF => ReadText(ref bytes, type & 0x1F),
            0xC0 => null,
            0xC2 => false,
            0xC3 => true,
            0xCA => Finite(BinaryPrimitives.ReadSingleBigEndian(Take(ref bytes, 4))),
            0xCB => Finite(BinaryPrimitives.ReadDoubleBigEndian(Take(ref bytes, 8))),
            0xCC => ReadLength(ref bytes, 1),
            0xCD => ReadLength(ref bytes, 2),
            0xCE => BinaryPrimitives.ReadUInt32BigEndian(Take(ref bytes, 4)),
            0xCF => BinaryPrimitives.ReadUInt64BigEndian(Take(ref bytes, 8)),
            0xD0 => (sbyte)Take(ref bytes, 1)[0],
            0xD1 => BinaryPrimitives.ReadInt16BigEndian(Take(ref bytes, 2)),
            0xD2 => BinaryPrimitives.ReadInt32BigEndian(Take(ref bytes, 4)),
            0xD3 => BinaryPrimitives.ReadInt64BigEndian(Take(ref bytes, 8)),
            0xD9 => ReadText(ref bytes, ReadLength(ref bytes, 1)),
            0xDA => ReadText(ref bytes, ReadLength(ref bytes, 2)),
            0xDB => ReadText(ref bytes, ReadLength(ref bytes, 4)),
            0xDC => ReadArray(ref bytes, ReadLength(ref bytes, 2), depth),
            0xDD => ReadArray(ref bytes, ReadLength(ref bytes, 4), depth),
            0xDE => ReadMap(ref bytes, ReadLength(ref bytes, 2), depth),
            0xDF => ReadMap(ref bytes, ReadLength(ref bytes, 4), depth),
            >= 0xE0 => (sbyte)type,
            _ => throw new JsonException($"The type {type:X2} has no counterpart in JSON."),
        };
    }

    private static JsonObject ReadMap(ref ReadOnlySpan<byte> bytes, int count, int depth)
    {
        var map = new JsonObject();
        for (int i = 0; i < count; i++)
        {
            string key = Read(ref bytes, depth + 1)?.ToString() ?? "";
            map[key] = Read(ref bytes, depth + 1);
        }

        return map;
    }

    private static JsonArray ReadArray(ref ReadOnlySpan<byte> bytes, int count, int depth)
    {
        var list = new JsonArray();
        for (int i = 0; i < count; i++)
            list.Add(Read(ref bytes, depth + 1));
        return list;
    }

    private static JsonNode ReadText(ref ReadOnlySpan<byte> bytes, int length) => JsonValue.Create(Encoding.UTF8.GetString(Take(ref bytes, length)));

    private static int ReadLength(ref ReadOnlySpan<byte> bytes, int size) => size switch
    {
        1 => Take(ref bytes, 1)[0],
        2 => BinaryPrimitives.ReadUInt16BigEndian(Take(ref bytes, 2)),
        _ => checked((int)BinaryPrimitives.ReadUInt32BigEndian(Take(ref bytes, 4))),
    };

    /// <summary>JSON has no infinity and the like.</summary>
    private static JsonNode? Finite(double number) => double.IsFinite(number) ? number : null;

    private static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> bytes, int length)
    {
        var taken = bytes[..length];
        bytes = bytes[length..];
        return taken;
    }
}
