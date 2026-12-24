using System.Text.Json;
using Sigil.Application.Models;
using Sigil.Application.Models.Events;

namespace Sigil.Infrastructure.Parsing;

/// <summary>
/// Reads the parts of a stored SDK payload that are only shown, never queried. SDKs differ in the shapes
/// they send, so anything unexpected is left out instead of failing the event.
/// </summary>
internal static class EventPayloadReader
{
    private const string HiddenValue = "[hidden]";
    private const int MaxValueLength = 8192;

    /// <summary>Words that mark a header as a credential, which is not repeated on screen.</summary>
    private static readonly string[] SecretHeaderWords = ["authorization", "cookie", "token", "secret", "api-key", "apikey", "password", "sentry-auth"];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static EventRequestResponse? ReadRequest(JsonElement root)
    {
        if (!TryGetObject(root, "request", out var request)) return null;

        var result = new EventRequestResponse(
            Text(request, "method"),
            Text(request, "url"),
            Text(request, "query_string"),
            ReadHeaders(request),
            Text(request, "data"));

        return result is { Method: null, Url: null, QueryString: null, Headers.Count: 0, Body: null } ? null : result;
    }

    /// <summary>Name and version from one of the contexts, such as "Firefox 144".</summary>
    private static string? ReadProduct(JsonElement root, string contextName)
    {
        if (!TryGetObject(root, "contexts", out var contexts)
            || !TryGetObject(contexts, contextName, out var context)
            || Text(context, "name") is not { } name)
            return null;

        return $"{name} {Text(context, "version")}".Trim();
    }

    /// <summary>What the payload says about the circumstances of an event. The user and environment are stored apart from it.</summary>
    public static EventTraits ReadTraits(JsonElement root) => new(
        User: null,
        Environment: null,
        Request: ReadRequest(root)?.Line(),
        Browser: ReadProduct(root, "browser"),
        Device: TryGetObject(root, "contexts", out var contexts) && TryGetObject(contexts, "device", out var device)
            ? DeviceName.From(key => Text(device, key))
            : null,
        System: ReadProduct(root, "os") ?? ReadProduct(root, "client_os"),
        Transaction: root.ValueKind == JsonValueKind.Object ? Text(root, "transaction") : null,
        Server: root.ValueKind == JsonValueKind.Object ? Text(root, "server_name") : null);

    public static List<EventContextResponse> ReadContexts(JsonElement root)
    {
        if (!TryGetObject(root, "contexts", out var contexts)) return [];

        var result = new List<EventContextResponse>();
        foreach (var context in contexts.EnumerateObject())
        {
            if (context.Value.ValueKind != JsonValueKind.Object) continue;

            var values = context.Value.EnumerateObject()
                .Where(property => property.Name != "type")
                .Select(property => (property.Name, Value: Format(property.Value)))
                .Where(property => property.Value is not null)
                .Select(property => new TagSummary(property.Name, property.Value!))
                .ToList();

            if (values.Count > 0)
                result.Add(new EventContextResponse(context.Name, values));
        }

        return result;
    }

    /// <summary>Headers arrive as an object, or as a list of name and value pairs.</summary>
    private static List<TagSummary> ReadHeaders(JsonElement request)
    {
        if (!request.TryGetProperty("headers", out var headers)) return [];

        IEnumerable<(string? Name, string? Value)> pairs = headers.ValueKind switch
        {
            JsonValueKind.Object => headers.EnumerateObject().Select(h => ((string?)h.Name, Format(h.Value))),
            JsonValueKind.Array => headers.EnumerateArray()
                .Where(h => h.ValueKind == JsonValueKind.Array && h.GetArrayLength() == 2)
                .Select(h => (Format(h[0]), Format(h[1]))),
            _ => [],
        };

        return pairs
            .Where(h => h.Name is not null && h.Value is not null)
            .Select(h => new TagSummary(h.Name!, IsSecret(h.Name!) ? HiddenValue : h.Value!))
            .OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsSecret(string header) =>
        SecretHeaderWords.Any(word => header.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetObject(JsonElement parent, string name, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object
               && parent.TryGetProperty(name, out value)
               && value.ValueKind == JsonValueKind.Object;
    }

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) ? Format(value) : null;

    private static string? Format(JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Object or JsonValueKind.Array => JsonSerializer.Serialize(value, Indented),
            _ => value.GetRawText(),
        };

        if (string.IsNullOrWhiteSpace(text)) return null;
        return text.Length > MaxValueLength ? $"{text[..MaxValueLength]}…" : text;
    }
}
