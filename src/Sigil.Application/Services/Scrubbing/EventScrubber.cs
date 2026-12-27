using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sigil.Application.Models.Scrubbing;

namespace Sigil.Application.Services.Scrubbing;

/// <summary>
/// Removes sensitive data from events: values of fields whose name says that they are secret, and text that looks like a
/// secret wherever it is. Keeps everything else as the SDK sent it.
/// </summary>
public sealed partial class EventScrubber
{
    /// <summary>Same text that the Sentry SDKs use.</summary>
    public const string Replacement = "[Filtered]";

    /// <summary>Parts of an event that hold names of packages and the like, which only look like fields.</summary>
    private static readonly HashSet<string> SkippedParts = ["modules", "sdk", "debug_meta"];

    /// <summary>Lines of source code around a frame. They name secrets all the time without containing one.</summary>
    private static readonly HashSet<string> SourceLines = ["context_line", "pre_context", "post_context"];

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = MaxDepth };
    private const int MaxDepth = 512;

    public static readonly EventScrubber Default = new(ScrubbingSettings.Default);

    private readonly bool _useDefaults;
    private readonly SensitiveNames _names;
    private readonly Regex[] _patterns;
    private readonly bool _isOff;

    /// <param name="settings">Entries that cannot be used are left out.</param>
    public EventScrubber(ScrubbingSettings settings)
    {
        _useDefaults = settings.UseDefaults;
        _names = new SensitiveNames(settings);
        _patterns = settings.Patterns.Select(p => TryCreatePattern(p, out var regex, out _) ? regex : null).OfType<Regex>().ToArray();
        _isOff = !_useDefaults && _patterns.Length == 0 && settings.Fields.Count == 0;
    }

    /// <summary>Reads a pattern of a user. It never takes longer than the text is long, whatever it says.</summary>
    /// <param name="problem">What is wrong with it.</param>
    public static bool TryCreatePattern(string pattern, [NotNullWhen(true)] out Regex? regex, [NotNullWhen(false)] out string? problem)
    {
        regex = null;
        problem = null;
        try
        {
            regex = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!regex.IsMatch("")) return true;

            problem = "it matches empty text";
        }
        catch (NotSupportedException)
        {
            problem = "lookarounds, backreferences and atomic groups cannot be used";
        }
        catch (ArgumentException ex)
        {
            problem = ex.Message;
        }

        regex = null;
        return false;
    }

    /// <summary>Scrubs the JSON of an event. Text that is not JSON is scrubbed as plain text.</summary>
    public string ScrubEvent(string json)
    {
        if (_isOff) return json;

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var buffer = new ArrayBufferWriter<byte>(json.Length + 256);
            var changed = false;
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
                Write(writer, document.RootElement, name: null, depth: 0, removeAll: false, ref changed);
            return changed ? Encoding.UTF8.GetString(buffer.WrittenSpan) : json;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not JSON, or with text that is not valid Unicode. The digestion reports it
            return ScrubText(json);
        }
    }

    /// <summary>Scrubs text that has no fields of its own.</summary>
    public string ScrubText(string text) => _isOff ? text : Scrub(text, isSource: false);

    /// <param name="name">Name of the field the value belongs to.</param>
    /// <param name="removeAll">Set inside of a field that is secret as a whole.</param>
    private void Write(Utf8JsonWriter writer, JsonElement value, string? name, int depth, bool removeAll, ref bool changed)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                bool isNamedPair = IsNamedPair(value, out bool pairIsSecret);
                foreach (var property in value.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    if (depth == 0 && SkippedParts.Contains(property.Name))
                        property.Value.WriteTo(writer);
                    else if (isNamedPair && property.Name == "value")
                        Write(writer, property.Value, null, depth + 1, removeAll || pairIsSecret, ref changed);
                    else
                        Write(writer, property.Value, property.Name, depth + 1, removeAll || _names.IsSecret(property.Name), ref changed);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                bool isPair = IsPair(value, out bool secondIsSecret);
                var index = 0;
                foreach (var item in value.EnumerateArray())
                    Write(writer, item, name, depth + 1, removeAll || (isPair && index++ == 1 && secondIsSecret), ref changed);
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                string text = value.GetString()!;
                string scrubbed = text.Length == 0 ? text
                    : removeAll ? Replacement
                    : name is not null && _names.IsKept(name) ? text
                    : Scrub(text, name is not null && SourceLines.Contains(name));
                changed |= !ReferenceEquals(scrubbed, text) && scrubbed != text;
                writer.WriteStringValue(scrubbed);
                break;

            case JsonValueKind.Number when removeAll || (_useDefaults && CardNumbers.IsCardNumber(value.GetRawText()) && (name is null || !_names.IsKept(name))):
                changed = true;
                writer.WriteStringValue(Replacement);
                break;

            default:
                value.WriteTo(writer);
                break;
        }
    }

    /// <summary>Whether an array is a header or tag in the form <c>["name", "value"]</c>.</summary>
    private bool IsPair(JsonElement array, out bool isSecret)
    {
        isSecret = false;
        if (array.GetArrayLength() != 2 || array[0].ValueKind != JsonValueKind.String) return false;

        isSecret = _names.IsSecret(array[0].GetString()!);
        return true;
    }

    /// <summary>Whether an object is a header or tag in the form <c>{"key": "name", "value": "value"}</c>.</summary>
    private bool IsNamedPair(JsonElement element, out bool isSecret)
    {
        isSecret = false;
        if (!element.TryGetProperty("value", out _) ||
            !(element.TryGetProperty("key", out var key) || element.TryGetProperty("name", out key)) || key.ValueKind != JsonValueKind.String) return false;

        isSecret = _names.IsSecret(key.GetString()!);
        return true;
    }

    private string Scrub(string text, bool isSource)
    {
        foreach (var pattern in _patterns)
            text = pattern.Replace(text, Replacement);

        if (!isSource && !_names.IsEmpty)
        {
            if (text.Contains('=')) text = Assignment().Replace(text, ReplaceSecret);
            if (text.Contains(':')) text = JsonProperty().Replace(text, ReplaceSecret);
        }

        if (!_useDefaults) return text;

        if (text.Contains("://")) text = UrlCredentials().Replace(text, $"$1{Replacement}@");
        text = AuthorizationScheme().Replace(text, $"$1 {Replacement}");
        text = KnownSecrets().Replace(text, Replacement);
        return CardNumbers.Replace(text, Replacement);
    }

    private string ReplaceSecret(Match match)
    {
        if (!_names.IsSecret(match.Groups["name"].Value)) return match.Value;

        string value = match.Groups["value"].Value;
        string quote = value[0] is '"' or '\'' ? value[..1] : "";
        return $"{match.Value[..^value.Length]}{quote}{Replacement}{quote}";
    }

    /// <summary>A part of a query string, a form or a connection string.</summary>
    [GeneratedRegex("""(?<![\w.\-])(?<name>[\w.\-\[\]]{1,100})=(?<value>"[^"]+"|'[^']+'|[^\s&;,"'<>]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    /// <summary>A field of JSON that is kept as text, such as the body of a request.</summary>
    [GeneratedRegex("""["'](?<name>[\w.\-]{1,100})["']\s*:\s*(?<value>"(?:[^"\\]|\\.)+"|'(?:[^'\\]|\\.)+'|-?\d[\d.]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex JsonProperty();

    [GeneratedRegex(@"\b([a-z][a-z0-9+.\-]*://)[^\s/:@?#]*:[^\s/@?#]+@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentials();

    /// <summary>Only with a digit or a sign inside, as "basic settings" is no secret.</summary>
    [GeneratedRegex(@"\b(Bearer|Basic|Digest)\s+(?=[A-Za-z\-._~+/]*[0-9=])[A-Za-z0-9\-._~+/]{8,}=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationScheme();

    /// <summary>Private keys, JSON web tokens, and tokens whose service gives them a prefix.</summary>
    [GeneratedRegex(
        """
        -----BEGIN[A-Z ]*PRIVATE[ ]KEY-----[\s\S]*?(?:-----END[A-Z ]*PRIVATE[ ]KEY-----|$)
        | \beyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]*
        | \bgh[pousr]_[A-Za-z0-9]{36,} | \bgithub_pat_[A-Za-z0-9_]{36,} | \bglpat-[A-Za-z0-9_\-]{20,}
        | \b[sr]k_(?:live|test)_[A-Za-z0-9]{16,} | \bxox[abeoprs]-[A-Za-z0-9\-]{10,} | \b(?:AKIA|ASIA)[A-Z0-9]{16}\b
        | \bsigil_[A-Za-z0-9_\-]{43}
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex KnownSecrets();
}
