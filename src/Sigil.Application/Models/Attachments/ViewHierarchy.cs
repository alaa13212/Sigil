using System.Text.Json;
using Sigil.Application.Services;

namespace Sigil.Application.Models.Attachments;

/// <summary>An element on the screen of an app, with those inside of it.</summary>
/// <param name="Details">Every other value the SDK sent, such as the position and whether it is visible.</param>
public sealed record ViewHierarchyNode(string Type, string? Identifier, IReadOnlyList<KeyValuePair<string, string>> Details, IReadOnlyList<ViewHierarchyNode> Children)
{
    private const int MaxDepth = 60;

    /// <summary>Reads the windows of a view hierarchy file.</summary>
    /// <exception cref="JsonException">The file is not a view hierarchy.</exception>
    public static IReadOnlyList<ViewHierarchyNode> Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
        return document.RootElement.Property("windows") is { ValueKind: JsonValueKind.Array } windows
            ? ReadAll(windows, 0)
            : throw new JsonException("The file has no windows.");
    }

    private static List<ViewHierarchyNode> ReadAll(JsonElement elements, int depth) =>
        elements.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => Read(e, depth)).ToList();

    private static ViewHierarchyNode Read(JsonElement element, int depth) => new(
        element.Text("type") ?? "Unknown",
        element.Text("identifier") ?? element.Text("tag"),
        element.EnumerateObject()
            .Where(p => p.Name is not ("type" or "identifier" or "children") && p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            .Select(p => KeyValuePair.Create(p.Name, p.Value.ToString()))
            .ToList(),
        depth < MaxDepth && element.Property("children") is { ValueKind: JsonValueKind.Array } children ? ReadAll(children, depth + 1) : []);
}
