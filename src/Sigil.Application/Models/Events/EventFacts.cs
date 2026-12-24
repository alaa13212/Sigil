using Sigil.Application.Services;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Events;

/// <summary>One of the facts that usually explain an event.</summary>
/// <param name="TagKey">Tag to list the other issues by, when the value is one.</param>
/// <param name="SaidByTags">Keys of the tags that say the same, which need not be listed next to the fact.</param>
public sealed record EventFact(string Label, string Value, string? TagKey = null, params string[] SaidByTags);

public static class EventFacts
{
    public static IReadOnlyList<EventFact> Of(EventDetailResponse e)
    {
        var facts = new List<EventFact>();

        Add("Request", e.Request?.Line(), null, "url");
        Add("Environment", e.Environment, "environment", "environment");
        Add("Release", e.Release, "release", "release");
        Add("User", First(e.User?.Email, e.User?.Username, e.User?.Identifier, e.User?.IpAddress), null, "user");
        Add("Device", Device() ?? Tag("device"), null, "device", "device.family");
        Add("Browser", Product("browser") ?? Tag("browser"), null, "browser", "browser.name");
        Add("System", Product("os") ?? Product("client_os") ?? Tag("os"), null, "os", "os.name", "client_os", "client_os.name");

        if ((Product("runtime") ?? Tag("runtime")) is { } runtime)
            Add("Runtime", runtime, null, "runtime", "runtime.name");
        else if (e.Platform != Platform.Other)
            Add("Runtime", PlatformInfoProvider.DisplayName(e.Platform), null);

        return facts;

        void Add(string label, string? value, string? tagKey, params string[] saidByTags)
        {
            if (!string.IsNullOrEmpty(value)) facts.Add(new EventFact(label, value, tagKey, saidByTags));
        }

        string? Tag(string key) => e.Tags.FirstOrDefault(t => t.Key == key)?.Value;

        string? Device() => Context("device") is { } device ? DeviceName.From(key => Read(device, key)) : null;

        string? Product(string name) =>
            Context(name) is { } context && Read(context, "name") is { } product ? $"{product} {Read(context, "version")}".Trim() : null;

        EventContextResponse? Context(string name) => e.Contexts?.FirstOrDefault(c => c.Name == name);
    }

    /// <summary>
    /// Keys of the tags that repeat a fact of the event, or its severity, which every page shows apart from the tags.
    /// </summary>
    public static IReadOnlySet<string> RepeatedTags(EventDetailResponse e) =>
        Of(e).SelectMany(f => f.SaidByTags).Append(LevelTag).ToHashSet();

    public const string LevelTag = "level";

    private static string? Read(EventContextResponse context, string key) => context.Values.FirstOrDefault(v => v.Key == key)?.Value;

    private static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrEmpty(v));
}
