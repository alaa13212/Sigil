using System.Text.RegularExpressions;

namespace Sigil.Application.Models.Issues;

/// <summary>A piece of an issue's message.</summary>
/// <param name="Text">The piece itself.</param>
/// <param name="Varies">Whether other events of the issue have another value here.</param>
public readonly record struct IssueTitlePart(string Text, bool Varies);

/// <summary>
/// Turns the stored title of an issue into one to read. The stored title is the normalized message that groups
/// events, with placeholders such as <c>{int}</c> where the values were.
/// </summary>
public static partial class IssueTitle
{
    private const string AnyValue = "…";

    /// <summary>The message of a representative event, or the stored title without its placeholders.</summary>
    public static string? Display(string? title, string? exampleMessage) =>
        !string.IsNullOrWhiteSpace(exampleMessage) ? exampleMessage : WithoutPlaceholders(title);

    /// <summary>
    /// The stored title with an ellipsis for every placeholder. It repeats no value of an event, which makes it
    /// the one to send to other systems.
    /// </summary>
    public static string? WithoutPlaceholders(string? title) =>
        title is null ? null : Placeholder().Replace(title, AnyValue);

    /// <summary>The text shared by the messages of the group, or <c>null</c> when they are all the same.</summary>
    /// <param name="title">Stored title of the issue.</param>
    /// <param name="exampleMessage">
    /// Message of a representative event. It tells the placeholder of a custom rule, whose name can be any word,
    /// from braces the application wrote itself: those are in the message too.
    /// </param>
    public static string? Pattern(string? title, string? exampleMessage = null)
    {
        if (title is null) return null;

        var pattern = NamedBraces().Replace(title, match =>
            Placeholder().IsMatch(match.Value) ||
            (!string.IsNullOrWhiteSpace(exampleMessage) && !exampleMessage.Contains(match.Value, StringComparison.Ordinal))
                ? AnyValue
                : match.Value);
        return pattern == title ? null : pattern;
    }

    /// <summary>
    /// A heading for a message of any length: its first line, cut at a word when it is longer than
    /// <paramref name="maxLength"/>.
    /// </summary>
    public static string Headline(string message, int maxLength = 120)
    {
        var text = message.Trim();
        var firstLine = text.Split('\n', 2)[0].TrimEnd();
        if (firstLine.Length <= maxLength)
            return firstLine.Length == text.Length ? firstLine : $"{firstLine.TrimEnd('.', ':', ' ')}{AnyValue}";

        var space = firstLine.LastIndexOf(' ', maxLength);
        return $"{firstLine[..(space > maxLength / 2 ? space : maxLength)].TrimEnd('.', ',', ':', ' ')}{AnyValue}";
    }

    /// <summary>
    /// Splits a message of the group into the text every message shares and the values that differ, or returns
    /// <c>null</c> when the message does not follow the pattern, as one that was cut short.
    /// </summary>
    /// <param name="message">Message of one event of the group.</param>
    /// <param name="pattern">The result of <see cref="Pattern"/> for the group.</param>
    public static IReadOnlyList<IssueTitlePart>? Split(string message, string pattern)
    {
        var literals = pattern.Split(AnyValue);
        if (literals.Length < 2 || !message.StartsWith(literals[0], StringComparison.Ordinal)) return null;

        var parts = new List<IssueTitlePart>();
        Add(literals[0], varies: false);
        var position = literals[0].Length;

        for (var i = 1; i < literals.Length; i++)
        {
            var literal = literals[i];
            var isLast = i == literals.Length - 1;

            // Two values side by side cannot be told apart, so they count as one
            if (literal.Length == 0 && !isLast) continue;
            if (position >= message.Length) return null;

            var next = !isLast ? message.IndexOf(literal, position + 1, StringComparison.Ordinal)
                : message.EndsWith(literal, StringComparison.Ordinal) ? message.Length - literal.Length
                : -1;
            if (next <= position) return null;

            Add(message[position..next], varies: true);
            Add(literal, varies: false);
            position = next + literal.Length;
        }

        return parts;

        void Add(string text, bool varies)
        {
            if (text.Length > 0) parts.Add(new IssueTitlePart(text, varies));
        }
    }

    /// <summary>Placeholders of the default normalization rules. Those of custom rules are the team's own words.</summary>
    [GeneratedRegex(@"\{(?:int|str|val|bool|hex|uuid|ip|email|url|urlpath|filepath|datetime|epoch|epochms)\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\{[A-Za-z_][A-Za-z0-9_]*\}")]
    private static partial Regex NamedBraces();
}
