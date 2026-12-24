using System.Diagnostics.CodeAnalysis;
using Sigil.Application.Models.NormalizationRules;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

/// <summary>
/// The rules a new project starts with. Projects keep their own copy, so when a pattern changes here, add the
/// old one to <see cref="Preset.FormerPatterns"/>: that is how unchanged copies in existing projects are found.
/// </summary>
internal static class DefaultNormalizationRules
{
    internal record Preset(
        [property: StringSyntax("regex")] string Pattern, string Replacement, string Description, params string[] FormerPatterns);

    public static readonly IReadOnlyList<Preset> All =
    [
        // Specific typed values first (so they're not caught by generic patterns)
        new(@"\b(?:\d{1,3}\.){3}\d{1,3}(:\d{4,6})?\b", "{ip}", "IP Addresses"),
        new(@"\b[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\b", "{uuid}", "UUIDs"),
        new(@"\b\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2}:\d{2}(?:\.\d{1,6}Z?)?)?\b", "{datetime}", "Dates",
            @"\b\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2}:\d{2}(?:\.\d{1,6})?)?\b"),
        new(@"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[A-Za-z]{2,}", "{email}", "Emails"),
        new(@"https?:\/\/[^\s/$.?#].[^\s]*", "{url}", "URLs"),
        new(@"/[A-Za-z0-9\-_]+(?:/[A-Za-z0-9\-_]+)*", "{urlpath}", "URL Paths"),
        new(@"(/\S+){2,}\b", "{filepath}", "File Paths",
            """(?:(?:[A-Za-z]:\\|\\\\)[^\\/:*?"<>|\r\n]+(?:\\[^\\/:*?"<>|\r\n]+)*|/(?:[^/\0]+/)*[^/\0]*)"""),

        new(@"\b\d{10}\b", "{epoch}", "Epoch seconds"),
        new(@"\b\d{13}\b", "{epochms}", "Epoch millis"),

        new(@"\b([Tt][Rr][Uu][Ee]|[Ff][Aa][Ll][Ss][Ee])\b", "{bool}", "Boolean Values"),

        // Quoted strings
        new(@"""([^""\{\}:]*?)""", "\"{str}\"", "Quoted Strings (Double Quotes)"),
        new(@"'([^'\{\}:]*?)'", "'{str}'", "Quoted Strings (Single Quotes)"),

        // Generic key-value pattern: "Key: value," or "Key: value)" or "Key: value]" or "Key: value}"
        // This normalizes variable values in structured messages
        new(@"(:\s*)\b(?=[^,(){}\[\]]*[^\d,(){}\[\]])[^,(){}\[\]]+\b(?=\s*[,)}\]])", "$1{val}", "Catch-all: Value of a Key: Value Pair",
            @"(:\s*)[^,(){}\[\]]+\b(?=\s*[,)}\]])"),

        new(@"\b\d+\b", "{int}", "Numbers"),
        new(@"\b[0-9A-Fa-f]{8,}\b", "{hex}", "Hexadecimal Numbers"),

        new(@"\b\d+(d|h|m|s)", "{int}$1", "Duration"),
    ];

    public static List<TextNormalizationRule> Create(DateTime createdAt) =>
        All.Select(preset => Create(preset, PriorityOf(preset), createdAt)).ToList();

    /// <summary>
    /// The defaults that <paramref name="rules"/> lacks or has in an old version. Rules the project wrote or
    /// edited are never included.
    /// </summary>
    public static List<DefaultRuleUpdate> FindUpdates(IReadOnlyCollection<TextNormalizationRule> rules)
    {
        var updates = new List<DefaultRuleUpdate>();
        foreach (var preset in All)
        {
            if (rules.Any(r => r.Pattern == preset.Pattern)) continue;

            var outdated = FindOutdated(rules, preset);
            if (outdated is null && rules.Any(r => HasNameOf(r, preset))) continue; // edited by the project

            updates.Add(new DefaultRuleUpdate(preset.Description, preset.Pattern, preset.Replacement, outdated?.Pattern));
        }

        return updates;
    }

    /// <summary>Applies the updates named in <paramref name="names"/> to <paramref name="rules"/>, adding to the list.</summary>
    public static void Apply(List<TextNormalizationRule> rules, IReadOnlyCollection<string> names, int projectId, DateTime now)
    {
        var updates = FindUpdates(rules).Select(u => u.Name).Where(names.Contains).ToHashSet();
        foreach (var preset in All.Where(p => updates.Contains(p.Description)))
        {
            if (FindOutdated(rules, preset) is { } outdated)
            {
                outdated.Pattern = preset.Pattern;
                continue;
            }

            var rule = Create(preset, FindPriority(rules, preset), now);
            rule.ProjectId = projectId;
            rules.Add(rule);
        }
    }

    private static TextNormalizationRule? FindOutdated(IEnumerable<TextNormalizationRule> rules, Preset preset) =>
        rules.FirstOrDefault(r => r.Replacement == preset.Replacement && preset.FormerPatterns.Contains(r.Pattern));

    /// <summary>
    /// Order decides what a rule gets to see, so a new rule goes right after the default before it. The copies
    /// of an older project have other priorities than those of a new one.
    /// </summary>
    private static int FindPriority(IReadOnlyCollection<TextNormalizationRule> rules, Preset preset)
    {
        var index = IndexOf(preset);
        var usual = PriorityOf(preset);
        var before = All.Take(index).Select(p => Find(rules, p)).OfType<TextNormalizationRule>().Select(r => (int?)r.Priority).Min();
        return before <= usual ? before.Value - 1 : usual;
    }

    private static TextNormalizationRule? Find(IEnumerable<TextNormalizationRule> rules, Preset preset) =>
        rules.FirstOrDefault(r => r.Pattern == preset.Pattern || HasNameOf(r, preset));

    /// <summary>Copies made before the name's spelling was corrected still say "Souble".</summary>
    private static bool HasNameOf(TextNormalizationRule rule, Preset preset) =>
        rule.Description?.Replace("(Souble Quotes)", "(Double Quotes)") == preset.Description;

    private static TextNormalizationRule Create(Preset preset, int priority, DateTime createdAt) => new()
    {
        Pattern = preset.Pattern,
        Replacement = preset.Replacement,
        Priority = priority,
        Enabled = true,
        Description = preset.Description,
        CreatedAt = createdAt,
    };

    private static int PriorityOf(Preset preset) => 1000 + (All.Count - IndexOf(preset)) * 10;

    private static int IndexOf(Preset preset) => All.TakeWhile(p => p.Description != preset.Description).Count();
}
