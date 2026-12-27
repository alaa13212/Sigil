using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Sigil.Domain.Ingestion;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Reads what Symbolicator says about native code.</summary>
internal static partial class NativeFrames
{
    /// <summary>Types of images that hold machine code.</summary>
    private static readonly HashSet<string> NativeTypes = ["macho", "apple", "elf", "symbolic", "pe", "pe_dotnet", "wasm"];

    private static readonly string[] CopiedFields =
        ["instruction_addr", "package", "lang", "symbol", "sym_addr", "function", "filename", "abs_path", "lineno", "pre_context", "context_line", "post_context", "trust"];

    public static bool IsNative(JsonObject image) => EventTraces.Text(image, "type") is { } type && NativeTypes.Contains(type);

    /// <summary>Writes what was found into a frame.</summary>
    /// <param name="frame">Frame of the SDK, or a new one.</param>
    public static JsonObject Apply(JsonObject frame, JsonObject found)
    {
        // The name of C# code that Unity turned into C++ is better known to the SDK, which knows it in C#
        bool keepsName = EventTraces.Text(frame, "module") is not null && EventTraces.Text(frame, "function") is not null;
        foreach (string field in CopiedFields)
        {
            if (found[field] is { } value && !(keepsName && field is "function"))
                frame[field] = value.DeepClone();
        }

        if (EventTraces.Number(frame, "lineno") is 0) frame.Remove("lineno");
        if (EventTraces.Text(frame, "filename") is null && (EventTraces.Text(frame, "abs_path") ?? FileNameOf(EventTraces.Text(frame, "package"))) is { } file)
            frame["filename"] = file;
        if (frame["in_app"] is null) frame["in_app"] = IsInApp(EventTraces.Text(frame, "package")) && !SystemPath().IsMatch(EventTraces.Text(frame, "abs_path") ?? "");
        return frame;
    }

    public static bool WasFound(JsonObject frame) => EventTraces.Text(frame, "status") == "symbolicated";

    private static string? FileNameOf(string? path) => path?.Split('/', '\\')[^1];

    /// <summary>Tells the code of the app from that of the system, by where the system keeps its files.</summary>
    private static bool IsInApp(string? package) => package is not null && !SystemPath().IsMatch(package) && !SdkLibrary().IsMatch(package);

    /// <summary>Lists the files of the app without debug information, of those that a stack trace needs.</summary>
    public static List<MissingSymbol> MissingOf(JsonObject answer)
    {
        var missing = new List<MissingSymbol>();
        foreach (var module in (answer["modules"] as JsonArray ?? []).OfType<JsonObject>())
        {
            string? file = EventTraces.Text(module, "code_file") ?? EventTraces.Text(module, "debug_file");
            if (EventTraces.Text(module, "debug_status") is "missing" or "malformed" && file is not null
                && EventTraces.Text(module, "debug_id") is { } debugId && IsInApp(file))
                missing.Add(new MissingSymbol(FileNameOf(file)!, debugId, SymbolKind.DebugFile));
        }

        return missing;
    }

    [GeneratedRegex(@"^(?:/usr/|/lib|/system/|/apex/|/vendor/|/System/|/private/preboot/|/Applications/Xcode|/data/dalvik-cache|linux-(?:gate|vdso)|\[vdso\]|[A-Za-z]:\\Windows\\|[A-Za-z]:\\dd\\|\\SystemRoot\\)|/Developer/(?:Library|Platforms)/|\.dylib$|^ntdll|^lib[^/]*\.so\.\d|^ld-linux|^kernel(?:32|base)", RegexOptions.IgnoreCase)]
    private static partial Regex SystemPath();

    /// <summary>The SDK itself, which is in the app but never at fault, and the engine of Unity.</summary>
    [GeneratedRegex(@"(?:^|[/\\])(?:lib)?(?:sentry(?:-android)?|crashpad_\w+|unity|main|UnityPlayer)\.(?:so|dll)$|/(?:Sentry|UnityFramework)\.framework/", RegexOptions.IgnoreCase)]
    private static partial Regex SdkLibrary();
}
