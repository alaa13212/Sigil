using System.IO.Compression;
using System.Text.Json;

namespace Sigil.Infrastructure.Uploads;

/// <summary>
/// The archive in which <c>sentry-cli</c> uploads source maps: a zip file whose <c>manifest.json</c> says what each file is.
/// </summary>
internal static class SourceMapBundle
{
    /// <param name="MinifiedPath">Address of the minified file, such as <c>~/static/app.js</c>.</param>
    internal sealed record Map(string MinifiedPath, Guid? DebugId, ZipArchiveEntry Content);

    private sealed record Entry(string Path, string Type, string Url, Dictionary<string, string> Headers);

    /// <exception cref="InvalidDataException">It is not such an archive.</exception>
    public static IReadOnlyList<Map> Read(ZipArchive archive)
    {
        var entries = ReadManifest(archive);
        var maps = entries.Where(e => e.Type == "source_map").ToList();
        var found = new List<Map>();
        foreach (var minified in entries.Where(e => e.Type == "minified_source"))
        {
            var id = DebugIdOf(minified);
            string? reference = minified.Headers.GetValueOrDefault("sourcemap") ?? minified.Headers.GetValueOrDefault("x-sourcemap");
            var map = maps.FirstOrDefault(m => reference is not null && m.Url == Resolve(minified.Url, reference))
                ?? maps.FirstOrDefault(m => id is not null && DebugIdOf(m) == id);
            if (map is not null && archive.GetEntry(map.Path) is { } content)
                found.Add(new Map(minified.Url, id ?? DebugIdOf(map), content));
        }

        // Some builds upload the maps without the files they belong to
        found.AddRange(maps
            .Where(m => DebugIdOf(m) is { } id && found.All(f => f.DebugId != id))
            .Select(m => archive.GetEntry(m.Path) is { } content ? new Map(WithoutMapEnding(m.Url), DebugIdOf(m), content) : null)
            .OfType<Map>());
        return found;
    }

    private static List<Entry> ReadManifest(ZipArchive archive)
    {
        var manifest = archive.GetEntry("manifest.json") ?? throw new InvalidDataException("The archive has no manifest.json.");
        try
        {
            using var stream = manifest.Open();
            using var json = JsonDocument.Parse(stream);
            if (!json.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object) return [];

            return files.EnumerateObject().Select(f => new Entry(
                f.Name,
                Text(f.Value, "type") ?? "",
                Text(f.Value, "url") ?? f.Name,
                f.Value.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object
                    ? headers.EnumerateObject().Where(h => h.Value.ValueKind == JsonValueKind.String).DistinctBy(h => h.Name.ToLowerInvariant()).ToDictionary(h => h.Name.ToLowerInvariant(), h => h.Value.GetString()!)
                    : [])).ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("The manifest.json of the archive cannot be read.", ex);
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Guid? DebugIdOf(Entry entry) => Guid.TryParse(entry.Headers.GetValueOrDefault("debug-id"), out var id) ? id : null;

    /// <summary>Reads a reference relative to the file it is in. <c>~</c> stands for any host.</summary>
    private static string Resolve(string url, string reference)
    {
        var root = new Uri("http://any-host/");
        var file = new Uri(root, url.StartsWith("~/", StringComparison.Ordinal) ? url[1..] : url);
        if (!Uri.TryCreate(file, reference.StartsWith("~/", StringComparison.Ordinal) ? reference[1..] : reference, out var resolved)) return reference;

        string address = resolved.Host == root.Host ? "~" + resolved.AbsolutePath : resolved.AbsoluteUri;
        return Uri.UnescapeDataString(address);
    }

    private static string WithoutMapEnding(string url) => url.EndsWith(".map", StringComparison.OrdinalIgnoreCase) ? url[..^4] : url;
}
