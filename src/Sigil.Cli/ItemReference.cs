using System.Globalization;
using System.Text.RegularExpressions;

namespace Sigil.Cli;

/// <summary>Reads what a person or an agent has at hand of an item: its id, or a link to it in the web interface.</summary>
internal static partial class ItemReference
{
    /// <returns>The issue, and the event the link was opened on when it names one.</returns>
    public static (int Id, long? EventId) Issue(string text, Uri server)
    {
        if (Number(text) is { } id) return (Fit(id, text), null);

        var link = Link(text, server, "an issue");
        if (IssuePath().Match(link.Path) is { Success: true } match && Number(match.Groups[1].Value) is { } linked)
            return (Fit(linked, text), link.EventId);

        throw new CliException($"'{text}' is not a link to an issue. It looks like {server}projects/1/issues/42.");
    }

    public static long Event(string text, Uri server)
    {
        if (Number(text) is { } id) return id;

        return Link(text, server, "an event").EventId
            ?? throw new CliException($"'{text}' names no event. For the link of an issue, use 'sigil issue view'.");
    }

    public static int Release(string text, Uri server)
    {
        if (Number(text) is { } id) return Fit(id, text);

        if (ReleasePath().Match(Link(text, server, "a release").Path) is { Success: true } match && Number(match.Groups[1].Value) is { } linked)
            return Fit(linked, text);

        throw new CliException($"'{text}' is not a link to a release. It looks like {server}projects/1/releases/42.");
    }

    /// <summary>Splits a link, after checking that it leads to <paramref name="server"/>: the same id is another item elsewhere.</summary>
    private static (string Path, long? EventId) Link(string text, Uri server, string what)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var link) || (link.Scheme != Uri.UriSchemeHttp && link.Scheme != Uri.UriSchemeHttps))
            throw new CliException($"'{text}' is neither the id of {what} nor a link to one.");

        // The scheme may differ, as behind a proxy that adds the encryption
        var samePort = link.Port == server.Port || (link.IsDefaultPort && server.IsDefaultPort);
        if (!string.Equals(link.Host, server.Host, StringComparison.OrdinalIgnoreCase) || !samePort
            || !link.AbsolutePath.StartsWith(server.AbsolutePath, StringComparison.OrdinalIgnoreCase))
            throw new CliException($"The link leads to {link.GetLeftPart(UriPartial.Authority)}, but you are connected to {server}. If both are the same server, use the id at the end of the link; otherwise choose the server with --url.");

        var eventId = EventParameter().Match(link.Query) is { Success: true } match ? Number(match.Groups[1].Value) : null;
        return (link.AbsolutePath[server.AbsolutePath.Length..], eventId);
    }

    private static long? Number(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static int Fit(long id, string text) =>
        id <= int.MaxValue ? (int)id : throw new CliException($"'{text}' has an id that is too large.");

    [GeneratedRegex(@"^projects/[0-9]+/issues/([0-9]+)/?$", RegexOptions.IgnoreCase)]
    private static partial Regex IssuePath();

    [GeneratedRegex(@"^projects/[0-9]+/releases/([0-9]+)/?$", RegexOptions.IgnoreCase)]
    private static partial Regex ReleasePath();

    [GeneratedRegex(@"[?&]event=([0-9]+)(?:&|$)", RegexOptions.IgnoreCase)]
    private static partial Regex EventParameter();
}
