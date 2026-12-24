namespace Sigil.Application.Models.Issues;

/// <summary>The part of a search query that is being typed: its last token.</summary>
/// <param name="Before">Everything ahead of the token, kept as it is.</param>
/// <param name="Key">Key of a <c>key:value</c> token, or <c>null</c> while there is no colon yet.</param>
/// <param name="Text">What was typed so far of the key, or of the value when there is a key.</param>
public sealed record SearchCompletion(string Before, string? Key, string Text)
{
    public static SearchCompletion At(string? search)
    {
        var query = search ?? "";
        var start = 0;
        var quoted = false;
        for (var i = 0; i < query.Length; i++)
        {
            if (query[i] == '"') quoted = !quoted;
            else if (query[i] == ' ' && !quoted) start = i + 1;
        }

        var token = query[start..];
        var colon = token.IndexOf(':');
        return colon > 0
            ? new SearchCompletion(query[..start], token[..colon], token[(colon + 1)..].Trim('"'))
            : new SearchCompletion(query[..start], null, token);
    }

    /// <summary>The query with the token turned into <paramref name="key"/>, ready for its value.</summary>
    public string WithKey(string key) => $"{Before}{key}:";

    /// <summary>The query with the token completed, and a space so the next one can follow.</summary>
    public string WithValue(string key, string value) =>
        $"{Before}{IssueSearchParser.Serialize(null, [(key, value)])} ";
}
