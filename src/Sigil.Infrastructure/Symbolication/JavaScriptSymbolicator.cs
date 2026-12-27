using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Sigil.Application.Models.SourceMaps;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Maps minified JavaScript back to the original files, with the source map that has the debug ID of the file.</summary>
internal partial class JavaScriptSymbolicator(SourceMapResolver sourceMaps) : IStackTraceSymbolicator
{
    private const string UnknownFunction = "<anonymous>";

    /// <summary>A minifier makes shorter names than this, which change with every build.</summary>
    private const int ShortestRealName = 3;

    public async Task<IReadOnlyList<MissingSymbol>> SymbolicateAsync(int projectId, EventTraces traces, CancellationToken ct)
    {
        var debugIds = new Dictionary<string, Guid>();
        foreach (var image in traces.Images.Where(i => EventTraces.Text(i, "type") == "sourcemap"))
        {
            if (EventTraces.Text(image, "code_file") is { } file && Guid.TryParse(EventTraces.Text(image, "debug_id"), out var id))
                debugIds[file] = id;
        }

        if (debugIds.Count == 0) return [];

        var maps = new Dictionary<Guid, SourceMapParser?>();
        var missing = new List<MissingSymbol>();
        foreach (var (holder, frames) in traces.All().ToList())
        {
            string? calledFunction = null;
            foreach (var frame in frames)
            {
                string? file = EventTraces.Text(frame, "abs_path") is { } path && debugIds.ContainsKey(path) ? path : EventTraces.Text(frame, "filename");
                string? function = calledFunction;
                calledFunction = null;
                if (file is null || !debugIds.TryGetValue(file, out var debugId) || EventTraces.Number(frame, "lineno") is not { } line) continue;

                if (!maps.TryGetValue(debugId, out var map))
                    maps[debugId] = map = await sourceMaps.FindByDebugIdAsync(projectId, debugId);
                if (map is null)
                {
                    missing.Add(new MissingSymbol(FileName(file), debugId.ToString(), SymbolKind.SourceMap));
                    continue;
                }

                // SDKs count columns from 1 and source maps from 0
                if (SourceMapResolver.Resolve(map, line, Math.Max(0, (EventTraces.Number(frame, "colno") ?? 1) - 1)) is not { } original) continue;

                traces.KeepOriginal(holder);
                frame["function"] = function ?? RealName(EventTraces.Text(frame, "function"));
                calledFunction = original.OriginalFunction;
                Apply(frame, original);
            }
        }

        return missing;
    }

    private static void Apply(JsonObject frame, ResolvedFrame original)
    {
        string file = CleanPath(original.OriginalFilename);
        frame["abs_path"] = original.OriginalFilename;
        frame["filename"] = file;
        frame["module"] = FileEnding().Replace(file, "");
        frame["lineno"] = original.OriginalLine;
        frame["colno"] = original.OriginalColumn + 1;
        if (IsLibrary(original.OriginalFilename)) frame["in_app"] = false;

        // The minified code around the frame says nothing any more
        frame.Remove("pre_context");
        frame.Remove("context_line");
        frame.Remove("post_context");
        if (original.Lines?.FirstOrDefault(l => l.LineNumber == original.OriginalLine) is not { } line) return;

        frame["pre_context"] = Texts(original.Lines.Where(l => l.LineNumber < original.OriginalLine).Select(l => l.Content));
        frame["context_line"] = WithoutZero(line.Content);
        frame["post_context"] = Texts(original.Lines.Where(l => l.LineNumber > original.OriginalLine).Select(l => l.Content));
    }

    private static JsonArray Texts(IEnumerable<string> lines) => new([.. lines.Select(l => (JsonNode)WithoutZero(l))]);

    /// <summary>PostgreSQL refuses the character.</summary>
    private static string WithoutZero(string text) => text.Replace("\0", "");

    /// <summary>
    /// The map does not say in which function a place is, only what is called there, which names the next frame. For the
    /// others the minified name stays when it is not a made-up one: minifiers keep the names of methods.
    /// </summary>
    private static string RealName(string? minified)
    {
        if (minified is null || LastName().Match(minified) is not { Success: true, Length: >= ShortestRealName } name) return UnknownFunction;

        // What comes before is the name of the class, such as in "u.checkout"
        return name.Index is > 0 and <= ShortestRealName ? name.Value : minified;
    }

    private static string CleanPath(string path)
    {
        path = BundlerPrefix().Replace(path, "");
        path = LeadingDots().Replace(path, "");
        int query = path.IndexOf('?');
        return query > 0 ? path[..query] : path;
    }

    private static bool IsLibrary(string path) => path.Contains("node_modules/") || path.Contains("webpack/runtime") || path.Contains("webpack/bootstrap");

    private static string FileName(string address) => address.Split('?')[0].TrimEnd('/').Split('/', '\\')[^1];

    [GeneratedRegex(@"^(?:webpack|webpack-internal|turbopack|vite|rollup|app)://(?:/|[^/]*/)")]
    private static partial Regex BundlerPrefix();

    [GeneratedRegex(@"^(?:\.{0,2}/)+")]
    private static partial Regex LeadingDots();

    [GeneratedRegex(@"\.[cm]?[jt]sx?$|\.vue$|\.svelte$")]
    private static partial Regex FileEnding();

    [GeneratedRegex(@"[\w$]+(?=>?$)")]
    private static partial Regex LastName();
}
