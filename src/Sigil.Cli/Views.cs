using Sigil.Application.Models;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Releases;

namespace Sigil.Cli;

/// <summary>Lays out the answers of the server for reading.</summary>
internal static class Views
{
    private const int TagValuesShown = 5;
    private const int BreadcrumbsShown = 20;

    public static void Projects(Screen screen, List<ProjectItem> projects) =>
        screen.Table(["ID", "PLATFORM", "NAME"], projects.Select(p => new[] { p.Id.ToString(), p.Platform.ToString(), p.Name }));

    public static void Issues(Screen screen, List<IssueSummary> issues) =>
        screen.Table(["ID", "LEVEL", "STATUS", "PRIORITY", "EVENTS", "LAST SEEN", "TITLE"], issues.Select(i => new[]
        {
            i.Id.ToString(), i.Level.ToString(), i.Status.ToString(), i.Priority.ToString(), i.OccurrenceCount.ToString(),
            screen.Ago(i.LastSeen), Title(i.ExceptionType, i.Title),
        }));

    public static void Events(Screen screen, List<EventSummary> events) =>
        screen.Table(["ID", "ISSUE", "LEVEL", "TIME", "RELEASE", "MESSAGE"], events.Select(e => new[]
        {
            e.Id.ToString(), e.IssueId?.ToString(), e.Level.ToString(), screen.Ago(e.Timestamp), e.Release,
            Title(e.ExceptionType, e.Message),
        }));

    public static void Releases(Screen screen, List<ReleaseHealthSummary> releases) =>
        screen.Table(["ID", "FIRST SEEN", "CRASH-FREE", "ADOPTION", "EVENTS", "NEW ISSUES", "REGRESSIONS", "AFFECTED ISSUES", "NAME"], releases.Select(r => new[]
        {
            r.Id.ToString(), screen.Ago(r.FirstSeenAt), SessionHealth.Format(r.Health?.CrashFreeSessions), SessionHealth.FormatAdoption(r.Health?.Adoption),
            r.TotalEvents.ToString(), r.NewIssues.ToString(),
            r.RegressionCount.ToString(), r.AffectedIssues.ToString(), r.RawName,
        }));

    public static void Release(Screen screen, ReleaseDetailResponse release)
    {
        screen.Line(release.RawName);
        screen.Line();
        screen.Fields(
            ("Version", release.SemanticVersion),
            ("Package", release.Package),
            ("Build", release.Build),
            ("Commit", release.CommitSha),
            ("First seen", screen.Moment(release.FirstSeenAt)),
            ("Crash-free sessions", Rate(release.Health?.CrashFreeSessions)),
            ("Crash-free users", Rate(release.Health?.CrashFreeUsers)),
            ("Adoption", release.Health is { } health ? SessionHealth.FormatAdoption(health.Adoption) : null),
            ("Events", release.TotalEvents.ToString()),
            ("New issues", release.NewIssues.ToString()),
            ("Regressions", release.RegressionCount.ToString()),
            ("Affected issues", release.AffectedIssues.ToString()));

        if (release.TopIssues.Count == 0) return;

        screen.Line();
        screen.Table(["ISSUE", "LEVEL", "NEW", "EVENTS", "TITLE"], release.TopIssues.Select(i => new[]
        {
            i.IssueId.ToString(), i.Level.ToString(), i.IsNew ? "yes" : "", i.EventCount.ToString(), Title(i.ExceptionType, i.Title),
        }));
    }

    private static string? Rate(decimal? rate) => rate is null ? null : SessionHealth.Format(rate);

    public static void Issue(Screen screen, IssueView view, Uri server, bool allFrames)
    {
        var issue = view.Issue;
        var title = Title(issue.ExceptionType, issue.Title);
        screen.Line(title);
        screen.Line();
        screen.Fields(
            ("Issue", issue.Id.ToString()),
            ("Link", new Uri(server, $"projects/{issue.ProjectId}/issues/{issue.Id}").ToString()),
            ("Status", issue.IgnoredUntil is { } until ? $"{issue.Status} {until.Describe()}" : issue.Status.ToString()),
            ("Level", issue.Level.ToString()),
            ("Priority", issue.Priority.ToString()),
            ("Culprit", issue.Culprit),
            ("Events", issue.OccurrenceCount.ToString()),
            ("First seen", screen.Moment(issue.FirstSeen)),
            ("Last seen", screen.Moment(issue.LastSeen)),
            ("First release", issue.FirstRelease),
            ("Last release", issue.LastRelease),
            ("Merged with", issue.MergeSet is { } set
                ? string.Join(", ", set.Members.Where(m => m.IssueId != issue.Id).Select(m => m.IssueId))
                : null),
            ("Tickets", string.Join(", ", (issue.ExternalLinks ?? []).Select(l => l.ExternalStatus is { Length: > 0 } status ? $"{l.ExternalUrl} ({status})" : l.ExternalUrl))));

        screen.Section("Tags", issue.Tags.Select(TagLine));

        if (view.Event is not { } e) return;

        screen.Line();
        screen.Line($"{(e.Id == issue.SuggestedEvent?.Id ? "Example event" : "Event")} {e.Id}, {screen.Moment(e.Timestamp)}");
        screen.Fields(Circumstances(e));
        EventBody(screen, e, title, allFrames);
    }

    public static void Event(Screen screen, EventView view, bool allFrames)
    {
        var e = view.Event;
        var title = Title(e.ExceptionType, e.Message);
        screen.Line(title);
        screen.Line();
        screen.Fields([
            ("Event", e.Id.ToString()),
            ("SDK event id", e.EventId),
            ("Issue", e.IssueId.ToString()),
            ("Time", screen.Moment(e.Timestamp)),
            ("Level", e.Level.ToString()),
            ("Platform", e.Platform.ToString()),
            ("Culprit", e.Culprit),
            .. Circumstances(e),
        ]);
        EventBody(screen, e, title, allFrames);

        screen.Section("Tags", e.Tags.Select(t => $"{t.Key}: {Screen.OneLine(t.Value)}"));
        screen.Section("Extra", (e.Extra ?? []).Select(x => $"{x.Key}: {x.Value}"));

        // The server sends the newest first, and those lead up to the event
        var breadcrumbs = view.Breadcrumbs.Take(BreadcrumbsShown).Reverse().ToList();
        var heading = breadcrumbs.Count < view.Breadcrumbs.Count
            ? $"Breadcrumbs (last {breadcrumbs.Count} of {view.Breadcrumbs.Count})"
            : "Breadcrumbs";
        screen.Section(heading, breadcrumbs.Select(b =>
            Screen.OneLine($"{b.Timestamp:HH:mm:ss} {(b.Category is null ? "" : $"[{b.Category}]")} {b.Message ?? DataLine(b.Data)}")));
    }

    private static (string Name, string? Value)[] Circumstances(EventDetailResponse e) =>
    [
        ("Release", e.Release),
        ("Environment", e.Environment),
        ("User", e.User is { } u ? u.Email ?? u.Username ?? u.Identifier ?? u.IpAddress : null),
        ("Request", e.Request?.Line()),
    ];

    /// <param name="title">Heading above the event, which often holds the whole message already.</param>
    private static void EventBody(Screen screen, EventDetailResponse e, string title, bool allFrames)
    {
        if (!string.IsNullOrWhiteSpace(e.Message) && !title.EndsWith(e.Message.Trim(), StringComparison.Ordinal))
            screen.Section("Message", [e.Message]);

        screen.Section("Stack trace (most recent call first)", Frames(e.StackFrames, allFrames));

        foreach (var exception in (e.Exceptions ?? []).Where(x => !x.IsPrimary))
        {
            var heading = $"Related: {Title(exception.Type, exception.Value)}";
            if (exception.StackFrames.Count > 0)
            {
                screen.Section(heading, Frames(exception.StackFrames, allFrames));
                continue;
            }

            screen.Line();
            screen.Line(heading);
        }
    }

    /// <summary>The frames of the application, with a count in place of those of its libraries.</summary>
    private static IEnumerable<string> Frames(List<StackFrameResponse> frames, bool all)
    {
        // Without a frame of the application, those of the libraries are all there is to see
        all = all || !frames.Any(f => f.InApp);

        var skipped = 0;
        foreach (var frame in frames)
        {
            if (!all && !frame.InApp)
            {
                skipped++;
                continue;
            }

            if (skipped > 0) yield return Skipped();
            skipped = 0;

            yield return FrameLine(frame);
            if (frame.InApp && !string.IsNullOrWhiteSpace(frame.ContextLine))
                yield return $"    > {frame.ContextLine.Trim()}";
        }

        if (skipped > 0) yield return Skipped();

        string Skipped() => $"… {skipped} library {(skipped == 1 ? "frame" : "frames")} (--all-frames shows them)";
    }

    private static string FrameLine(StackFrameResponse frame)
    {
        var function = frame.Function ?? "<unknown>";
        if (!string.IsNullOrEmpty(frame.Module) && !function.StartsWith(frame.Module, StringComparison.Ordinal))
            function = $"{frame.Module}.{function}";
        if (string.IsNullOrEmpty(frame.Filename)) return $"at {function}";

        var position = frame.LineNumber is { } line ? $":{line}{(frame.ColumnNumber is { } column ? $":{column}" : "")}" : "";
        return $"at {function} in {frame.Filename}{position}";
    }

    private static string TagLine(IssueTagGroup tag)
    {
        var values = tag.Values.Take(TagValuesShown).Select(v => $"{Screen.OneLine(v.Value)} ({v.Count})");
        var rest = tag.Values.Count - TagValuesShown;
        return $"{tag.Key}: {string.Join(", ", values)}{(rest > 0 ? $", and {rest} more" : "")}";
    }

    private static string DataLine(Dictionary<string, object>? data) =>
        string.Join(' ', (data ?? []).Select(d => $"{d.Key}={d.Value}"));

    /// <summary>Exception type and message, on one line.</summary>
    private static string Title(string? type, string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return type ?? "(no message)";

        var text = IssueTitle.Headline(message, 200);
        return type is null || text.StartsWith(type, StringComparison.Ordinal) ? text : $"{type}: {text}";
    }
}
