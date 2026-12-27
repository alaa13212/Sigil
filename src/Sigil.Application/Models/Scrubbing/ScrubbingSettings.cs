namespace Sigil.Application.Models.Scrubbing;

/// <summary>What is removed from the events of a project before they are stored.</summary>
/// <param name="UseDefaults">Removes what usually is a secret: passwords, tokens, keys, cookies and card numbers.</param>
/// <param name="Fields">Names of more fields to remove. A <c>*</c> stands for any characters.</param>
/// <param name="KeepFields">Names of fields that stay as they are, even if they look like a secret.</param>
/// <param name="Patterns">Regular expressions for text to remove wherever it occurs.</param>
public sealed record ScrubbingSettings(
    bool UseDefaults,
    IReadOnlyList<string> Fields,
    IReadOnlyList<string> KeepFields,
    IReadOnlyList<string> Patterns)
{
    public static readonly ScrubbingSettings Default = new(true, [], [], []);
}
