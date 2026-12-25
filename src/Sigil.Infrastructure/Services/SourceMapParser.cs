using System.Text.Json;

namespace Sigil.Infrastructure.Services;

/// <summary>
/// Minimal Source Map V3 parser implementing the spec at
/// https://tc39.es/source-map-spec/
/// </summary>
internal sealed class SourceMapParser
{
    /// <summary>Protects the server from a map that says it starts at a line far away.</summary>
    private const int MaxLines = 10_000_000;

    private readonly string[] _sources;
    private readonly string[] _names;
    private readonly string?[] _contents;

    // Indexed by [generatedLine][segmentIndex] = (genCol, srcIdx, origLine, origCol, nameIdx?)
    private readonly SegmentEntry[][] _segments;

    private SourceMapParser(string[] sources, string[] names, string?[] contents, SegmentEntry[][] segments)
    {
        _sources = sources;
        _names = names;
        _contents = contents;
        _segments = segments;
    }

    public static SourceMapParser? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("sections", out var sections) ? ReadSections(sections) : ReadMap(doc.RootElement);
        }
        catch
        {
            return null;
        }
    }

    private static SourceMapParser? ReadMap(JsonElement root)
    {
        if (!root.TryGetProperty("mappings", out var mappingsEl))
            return null;

        string sourceRoot = root.TryGetProperty("sourceRoot", out var rootEl) && rootEl.ValueKind == JsonValueKind.String ? rootEl.GetString()!.TrimEnd('/') : "";
        var sources = ReadTexts(root, "sources").Select(s => sourceRoot.Length == 0 || s is null || s.StartsWith('/') || s.Contains("://") ? s ?? "" : $"{sourceRoot}/{s}").ToArray();
        var names = ReadTexts(root, "names").Select(n => n ?? "").ToArray();
        return new SourceMapParser(sources, names, ReadTexts(root, "sourcesContent"), DecodeMappings(mappingsEl.GetString() ?? ""));
    }

    /// <summary>Reads a map that consists of others, each for a part of the file. Some bundlers write them, as they are faster to make.</summary>
    private static SourceMapParser ReadSections(JsonElement sections)
    {
        var sources = new List<string>();
        var names = new List<string>();
        var contents = new List<string?>();
        var lines = new List<List<SegmentEntry>>();
        foreach (var section in sections.EnumerateArray())
        {
            if (!section.TryGetProperty("map", out var mapEl) || ReadMap(mapEl) is not { } map) continue;

            var offset = section.GetProperty("offset");
            int firstLine = offset.GetProperty("line").GetInt32(), firstColumn = offset.GetProperty("column").GetInt32();
            if (firstLine < 0 || firstLine > MaxLines) continue;

            for (int i = 0; i < map._segments.Length; i++)
            {
                while (lines.Count <= firstLine + i) lines.Add([]);
                foreach (var segment in map._segments[i])
                {
                    var moved = segment;
                    if (i == 0) moved.GeneratedColumn += firstColumn;
                    moved.SourceIndex += sources.Count;
                    moved.NameIndex += names.Count;
                    lines[firstLine + i].Add(moved);
                }
            }

            contents.AddRange(Enumerable.Range(0, map._sources.Length).Select(i => map._contents.ElementAtOrDefault(i)));
            sources.AddRange(map._sources);
            names.AddRange(map._names);
        }

        return new SourceMapParser([.. sources], [.. names], [.. contents], [.. lines.Select(l => l.ToArray())]);
    }

    private static string?[] ReadTexts(JsonElement root, string name) =>
        root.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null).ToArray()
            : [];

    /// <summary>Lines of an original file, or null if the map does not contain the file.</summary>
    public string[]? GetSourceLines(string filename)
    {
        int index = Array.IndexOf(_sources, filename);
        return _contents.ElementAtOrDefault(index < 0 ? int.MaxValue : index)?.Split('\n');
    }

    /// <summary>
    /// Returns (originalFilename, originalLine, originalColumn, originalFunction?) for
    /// the given generated (0-based) line and column, or null if no mapping found.
    /// </summary>
    public (string? Filename, int Line, int Column, string? Function)? GetOriginalPosition(int generatedLine, int generatedColumn)
    {
        if (generatedLine < 0 || generatedLine >= _segments.Length)
            return null;

        var line = _segments[generatedLine];
        if (line.Length == 0)
            return null;

        // Binary search for the best matching segment (largest genCol <= generatedColumn)
        int lo = 0, hi = line.Length - 1, best = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (line[mid].GeneratedColumn <= generatedColumn)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (best < 0)
            return null;

        var seg = line[best];
        if (!seg.HasSource)
            return null;

        var filename = seg.SourceIndex < _sources.Length ? _sources[seg.SourceIndex] : null;
        var function = seg.HasName && seg.NameIndex < _names.Length ? _names[seg.NameIndex] : null;
        return (filename, seg.OriginalLine, seg.OriginalColumn, function);
    }

    private static SegmentEntry[][] DecodeMappings(string mappings)
    {
        var lines = mappings.Split(';');
        var result = new SegmentEntry[lines.Length][];

        int srcIdx = 0, origLine = 0, origCol = 0, nameIdx = 0;

        for (int li = 0; li < lines.Length; li++)
        {
            var lineStr = lines[li];
            if (string.IsNullOrEmpty(lineStr))
            {
                result[li] = [];
                continue;
            }

            var segs = lineStr.Split(',');
            var entries = new List<SegmentEntry>(segs.Length);
            int genCol = 0;

            foreach (var seg in segs)
            {
                if (string.IsNullOrEmpty(seg)) continue;
                var fields = DecodeVlqGroup(seg);
                if (fields.Length == 0) continue;

                genCol += fields[0];
                var entry = new SegmentEntry { GeneratedColumn = genCol };

                if (fields.Length >= 4)
                {
                    srcIdx += fields[1];
                    origLine += fields[2];
                    origCol += fields[3];
                    entry.HasSource = true;
                    entry.SourceIndex = srcIdx;
                    entry.OriginalLine = origLine;
                    entry.OriginalColumn = origCol;

                    if (fields.Length >= 5)
                    {
                        nameIdx += fields[4];
                        entry.HasName = true;
                        entry.NameIndex = nameIdx;
                    }
                }

                entries.Add(entry);
            }

            result[li] = [.. entries];

            // Reset genCol for next line; other state is carried forward
            // (genCol is relative per line, others are cumulative across lines)
        }

        return result;
    }

    private static int[] DecodeVlqGroup(string encoded)
    {
        var result = new List<int>();
        int i = 0;
        while (i < encoded.Length)
        {
            (int value, int consumed) = DecodeVlq(encoded, i);
            result.Add(value);
            i += consumed;
        }
        return [.. result];
    }

    private static (int Value, int Consumed) DecodeVlq(string encoded, int offset)
    {
        int result = 0, shift = 0, consumed = 0;

        while (offset + consumed < encoded.Length)
        {
            int digit = Base64Value(encoded[offset + consumed]);
            consumed++;
            result |= (digit & 0x1F) << shift;
            shift += 5;
            if ((digit & 0x20) == 0)
                break;
        }

        // LSB is sign bit in VLQ
        int value = (result & 1) != 0 ? -(result >> 1) : result >> 1;
        return (value, consumed);
    }

    private static int Base64Value(char c) => c switch
    {
        >= 'A' and <= 'Z' => c - 'A',
        >= 'a' and <= 'z' => c - 'a' + 26,
        >= '0' and <= '9' => c - '0' + 52,
        '+' => 62,
        '/' => 63,
        _ => throw new FormatException($"Invalid Base64 VLQ character: {c}")
    };

    private struct SegmentEntry
    {
        public int GeneratedColumn;
        public bool HasSource;
        public int SourceIndex;
        public int OriginalLine;
        public int OriginalColumn;
        public bool HasName;
        public int NameIndex;
    }
}
