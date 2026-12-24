using System.Text.RegularExpressions;

namespace Sigil.Application.Models.Issues;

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
    public static string? Pattern(string? title) =>
        title is not null && Placeholder().IsMatch(title) ? WithoutPlaceholders(title) : null;

    /// <summary>Placeholders of the default normalization rules. Those of custom rules are the team's own words.</summary>
    [GeneratedRegex(@"\{(?:int|str|val|bool|hex|uuid|ip|email|url|urlpath|filepath|datetime|epoch|epochms)\}")]
    private static partial Regex Placeholder();
}
