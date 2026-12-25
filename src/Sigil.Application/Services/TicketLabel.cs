using Sigil.Application.Models.IssueTrackers;
using Sigil.Domain.Enums;

namespace Sigil.Application.Services;

/// <summary>Names a linked ticket the way its tracker does.</summary>
public static class TicketLabel
{
    private const string LinearIssueSegment = "issue";

    public static string For(ExternalIssueLinkResponse link) => link.TrackerType switch
    {
        TrackerType.Jira => link.ExternalId,
        TrackerType.GitHub => $"#{link.ExternalId}",
        TrackerType.Linear => LinearKey(link.ExternalUrl) ?? "Linear issue",
        // Asana has no name for a task but a long number
        _ => $"{link.TrackerType} task",
    };

    /// <summary>The key in a URL such as <c>https://linear.app/acme/issue/ENG-12/title</c>. The stored id is not one people know.</summary>
    private static string? LinearKey(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var index = Array.IndexOf(segments, LinearIssueSegment);
        return index >= 0 && index + 1 < segments.Length ? segments[index + 1] : null;
    }
}
