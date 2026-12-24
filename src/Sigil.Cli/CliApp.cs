using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Sigil.Application.Models;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.Events;
using Sigil.Domain.Enums;

namespace Sigil.Cli;

/// <summary>The commands of <c>sigil</c>.</summary>
internal sealed class CliApp(CliEnvironment environment)
{
    private const string UrlVariable = "SIGIL_URL";
    private const string TokenVariable = "SIGIL_TOKEN";
    private const string ProjectVariable = "SIGIL_PROJECT";
    private const int MaxPageSize = 100;

    private readonly Option<string?> _url = new("--url")
    {
        Description = $"Address of the Sigil server. Defaults to {UrlVariable}, then to the one of 'sigil login'",
        HelpName = "url",
        Recursive = true,
    };

    private readonly Option<bool> _json = new("--json") { Description = "Write the result as JSON" };

    private readonly Option<string?> _project = new("--project", "-p")
    {
        Description = $"Id or name of the project. Defaults to {ProjectVariable}, then to your only project",
        HelpName = "project",
    };

    private readonly Option<bool> _allFrames = new("--all-frames") { Description = "Show the stack frames of libraries too" };
    private readonly Option<int> _page = OptionParsers.Range("--page", "Page to show", 1, 1, int.MaxValue);
    private readonly Option<int> _limit = OptionParsers.Range("--limit", $"Items per page, at most {MaxPageSize}", 30, 1, MaxPageSize);
    private readonly Option<bool> _ascending = new("--asc") { Description = "Sort in ascending order" };
    private readonly Option<DateTimeOffset?> _since = OptionParsers.Moment("--since", "Only what occurred since", environment.Time, endOfDay: false);
    private readonly Option<DateTimeOffset?> _until = OptionParsers.Moment("--until", "Only what occurred until", environment.Time, endOfDay: true);

    private readonly Option<string?> _level = OptionParsers.Choice("--level", "Only this level",
        ("debug", nameof(Severity.Debug)), ("info", nameof(Severity.Info)), ("warning", nameof(Severity.Warning)), ("error", nameof(Severity.Error)), ("fatal", nameof(Severity.Fatal)));

    private readonly Argument<string[]> _search = new("search")
    {
        Description = "Text to search for, and key:value filters on tags such as environment:production",
        Arity = ArgumentArity.ZeroOrMore,
    };

    public async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        // A search may begin with @, which would otherwise name a file of arguments
        var parsed = CreateRoot().Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        try
        {
            return await parsed.InvokeAsync(new InvocationConfiguration
            {
                Output = environment.Output,
                Error = environment.Error,
                EnableDefaultExceptionHandler = false,
            }, ct);
        }
        catch (CliException ex)
        {
            environment.Error.WriteLine(Screen.Clean($"error: {ex.Message}"));
            return 1;
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
    }

    private RootCommand CreateRoot() => new("Reads issues, events and releases from a Sigil server.")
    {
        _url,
        CreateLogin(),
        CreateLogout(),
        CreateStatus(),
        Group("project", "projects", "Projects you can see", CreateProjectList()),
        Group("issue", "issues", "Groups of events with the same cause", CreateIssueList(), CreateIssueView()),
        Group("event", "events", "Single occurrences of an issue", CreateEventList(), CreateEventView()),
        Group("release", "releases", "Versions of an application", CreateReleaseList(), CreateReleaseView()),
    };

    private static Command Group(string name, string alias, string description, params Command[] commands)
    {
        var group = new Command(name, description);
        group.Aliases.Add(alias);
        foreach (var command in commands) group.Subcommands.Add(command);
        return group;
    }

    // ── Connection ───────────────────────────────────────────────────────────

    private Command CreateLogin()
    {
        var withToken = new Option<bool>("--with-token") { Description = "Enter an API token from Settings → API Tokens in place of using the browser. Implied when the input is piped" };
        var noBrowser = new Option<bool>("--no-browser") { Description = "Show the address to open, without opening it" };
        var command = new Command("login", "Sign in to a server through the browser, or with an API token") { withToken, noBrowser };
        command.SetAction(async (parsed, ct) =>
        {
            var previous = LoadReadable();
            var url = ParseUrl(parsed.GetValue(_url) ?? Variable(UrlVariable) ?? PromptForUrl(previous));

            var token = parsed.GetValue(withToken) || environment.InputRedirected
                ? null
                : await SignInWithBrowserAsync(url, open: !parsed.GetValue(noBrowser), ct);
            var fromBrowser = token is not null;
            token ??= PromptForToken();

            using var api = new SigilApi(environment.Http, url, token);
            var user = await api.GetUserAsync(ct);
            environment.Settings.Save(new Settings(url.ToString(), token, fromBrowser));

            // Nothing knows the replaced token anymore
            if (previous is { FromBrowser: true } && previous.Token != token) await TryRevokeAsync(previous, ct);

            environment.Error.WriteLine(Screen.Clean($"Connected to {url} as {user.Email}. The token is stored in {environment.Settings.Path}."));
            if (url.Scheme == Uri.UriSchemeHttp && !url.IsLoopback)
                environment.Error.WriteLine("warning: this address is not encrypted, so others on the network can read the token.");
            if (Variable(TokenVariable) is not null)
                environment.Error.WriteLine($"warning: {TokenVariable} is set, and other commands use it in place of this login.");
        });
        return command;
    }

    /// <returns>The token, or <c>null</c> when the server cannot sign in this way.</returns>
    private async Task<string?> SignInWithBrowserAsync(Uri url, bool open, CancellationToken ct)
    {
        using var api = new SigilApi(environment.Http, url, null);
        if (await api.StartLoginAsync(environment.MachineName, ct) is not { } login)
        {
            environment.Error.WriteLine("This server is too old to sign in through the browser. Create a token in Settings → API Tokens.");
            return null;
        }

        var page = new Uri(url, $"{CliLoginDefaults.PagePath}?code={Uri.EscapeDataString(login.UserCode)}");
        environment.Error.WriteLine(Screen.Clean($"Open {page.AbsoluteUri}\nand approve the login if it shows this code: {login.UserCode}\n"));
        if (open) environment.OpenBrowser(page);
        environment.Error.WriteLine("Waiting for your approval. Press Ctrl+C to cancel.");

        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(login.Interval, 1, 60)), environment.Time, ct);
            var result = await api.CompleteLoginAsync(login.DeviceCode, ct);
            switch (result.Status)
            {
                case CliLoginStatus.Pending:
                    continue;
                case CliLoginStatus.Approved when result.Token is { } token:
                    return token;
                case CliLoginStatus.Denied:
                    throw new CliException("The login was refused in the browser.");
                default:
                    throw new CliException("The login was not approved in time. Run 'sigil login' to try again.");
            }
        }
    }

    private string? PromptForUrl(Settings? previous)
    {
        if (previous is null) return environment.Prompt("Address of the Sigil server", false);

        var typed = environment.Prompt($"Address of the Sigil server [{previous.Url}]", false);
        return string.IsNullOrWhiteSpace(typed) ? previous.Url : typed;
    }

    private string PromptForToken()
    {
        var token = environment.Prompt("API token", true)?.Trim();
        return string.IsNullOrEmpty(token)
            ? throw new CliException("An API token is required. Create one in Settings → API Tokens, or run 'sigil login' in a terminal to use the browser.")
            : token;
    }

    private Command CreateLogout()
    {
        var command = new Command("logout", "Forget the server and its token on this machine, and revoke the token if the login made it");
        command.SetAction(async (_, ct) =>
        {
            var settings = LoadReadable();
            if (!environment.Settings.Delete())
                environment.Error.WriteLine("Not logged in.");
            else if (settings is { FromBrowser: true } && await TryRevokeAsync(settings, ct))
                environment.Error.WriteLine("Logged out, and revoked the token.");
            else
                environment.Error.WriteLine("Logged out. The token still works until you revoke it in Settings → API Tokens.");
        });
        return command;
    }

    /// <summary>The stored login, or <c>null</c> also when its file is damaged and about to be replaced.</summary>
    private Settings? LoadReadable()
    {
        try
        {
            return environment.Settings.Load();
        }
        catch (CliException)
        {
            return null;
        }
    }

    /// <summary>Revokes a token that is no longer stored. A server that is gone must not keep the user from going on.</summary>
    private async Task<bool> TryRevokeAsync(Settings settings, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var api = new SigilApi(environment.Http, ParseUrl(settings.Url), null);
            return await api.RevokeAsync(settings.Token, timeout.Token);
        }
        catch (CliException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private Command CreateStatus()
    {
        var command = new Command("status", "Show the server and account in use");
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var user = await api.GetUserAsync(ct);
            CreateScreen().Fields(("Server", api.Url.ToString()), ("Account", user.Email));
        });
        return command;
    }

    // ── Projects ─────────────────────────────────────────────────────────────

    private Command CreateProjectList()
    {
        var command = new Command("list", "List the projects you can see") { _json };
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var projects = (await api.GetProjectsAsync(ct)).Select(p => new ProjectItem(p.Id, p.Name, p.Platform)).ToList();
            if (parsed.GetValue(_json)) WriteJson(projects, CliJson.Shared.ListProjectItem);
            else if (projects.Count == 0) environment.Error.WriteLine("No projects.");
            else Views.Projects(CreateScreen(), projects);
        });
        return command;
    }

    // ── Issues ───────────────────────────────────────────────────────────────

    private Command CreateIssueList()
    {
        var status = OptionParsers.Choice("--status", "Status, open by default",
            ("open", nameof(IssueStatus.Open)), ("resolved", nameof(IssueStatus.Resolved)), ("resolved-in-future", nameof(IssueStatus.ResolvedInFuture)),
            ("ignored", nameof(IssueStatus.Ignored)), ("all", ""));
        var priority = OptionParsers.Choice("--priority", "Only this priority",
            ("low", nameof(Priority.Low)), ("medium", nameof(Priority.Medium)), ("high", nameof(Priority.High)));
        var sort = OptionParsers.Choice("--sort", "Order, by last-seen by default",
            ("last-seen", nameof(IssueSortBy.LastSeen)), ("first-seen", nameof(IssueSortBy.FirstSeen)), ("events", nameof(IssueSortBy.OccurrenceCount)),
            ("priority", nameof(IssueSortBy.Priority)), ("level", nameof(IssueSortBy.Level)));

        var command = new Command("list", "List the issues of a project. The search also takes is:mine, is:unassigned, is:unviewed, is:bookmarked and release:<name>")
        {
            _search, _project, status, _level, priority, _since, _until, sort, _ascending, _limit, _page, _json,
        };
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var project = await ResolveProjectAsync(api, parsed, ct);
            var query = ListQuery(parsed)
                .Add("status", parsed.GetValue(status) ?? nameof(IssueStatus.Open))
                .Add("priority", parsed.GetValue(priority))
                .Add("sortBy", parsed.GetValue(sort) ?? nameof(IssueSortBy.LastSeen));
            WritePage(parsed, await api.GetIssuesAsync(project, query, ct), CliJson.Shared.PagedResponseIssueSummary, Views.Issues, "issues");
        });
        return command;
    }

    private Command CreateIssueView()
    {
        var id = new Argument<string>("issue") { Description = "Id of the issue, or its link in quotes. A link to one of its events shows that event" };
        var command = new Command("view", "Show an issue with the stack trace of an example event") { id, _allFrames, _json };
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var (issueId, linkedEventId) = ItemReference.Issue(parsed.GetRequiredValue(id), api.Url);
            var issue = await api.GetIssueAsync(issueId, ct);
            var eventId = linkedEventId ?? issue.SuggestedEvent?.Id;
            var view = new IssueView(issue, eventId is { } e ? await api.FindEventAsync(e, ct) : null);
            if (linkedEventId is not null && view.Event is null)
                environment.Error.WriteLine($"warning: event {linkedEventId} of the link is no longer stored.");

            if (parsed.GetValue(_json)) WriteJson(view, CliJson.Shared.IssueView);
            else Views.Issue(CreateScreen(), view, api.Url, parsed.GetValue(_allFrames));
        });
        return command;
    }

    // ── Events ───────────────────────────────────────────────────────────────

    private Command CreateEventList()
    {
        var issue = new Option<string?>("--issue", "-i") { Description = "Id or link of an issue, to list its events in place of those of a project", HelpName = "issue" };
        var command = new Command("list", "List the events of a project or an issue, newest first")
        {
            _search, _project, issue, _level, _since, _until, _ascending, _limit, _page, _json,
        };
        command.Validators.Add(result =>
        {
            if (result.GetResult(issue) is not null && result.GetResult(_project) is not null)
                result.AddError("Use either --issue or --project.");
        });
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var query = ListQuery(parsed);
            PagedResponse<EventSummary> events = parsed.GetValue(issue) is { } issueText
                ? await api.GetIssueEventsAsync(ItemReference.Issue(issueText, api.Url).Id, query, ct)
                : await api.GetProjectEventsAsync(await ResolveProjectAsync(api, parsed, ct), query, ct);
            WritePage(parsed, events, CliJson.Shared.PagedResponseEventSummary, Views.Events, "events");
        });
        return command;
    }

    private Command CreateEventView()
    {
        var id = new Argument<string>("event") { Description = "Id of the event, as in 'sigil event list', or its link in quotes" };
        var command = new Command("view", "Show an event with its stack trace, tags and breadcrumbs") { id, _allFrames, _json };
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var eventId = ItemReference.Event(parsed.GetRequiredValue(id), api.Url);
            var view = new EventView(await api.GetEventAsync(eventId, ct), await api.GetBreadcrumbsAsync(eventId, ct));
            if (parsed.GetValue(_json)) WriteJson(view, CliJson.Shared.EventView);
            else Views.Event(CreateScreen(), view, parsed.GetValue(_allFrames));
        });
        return command;
    }

    // ── Releases ─────────────────────────────────────────────────────────────

    private Command CreateReleaseList()
    {
        var command = new Command("list", "List the releases of a project, newest first") { _project, _limit, _page, _json };
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var project = await ResolveProjectAsync(api, parsed, ct);
            WritePage(parsed, await api.GetReleasesAsync(project, PageQuery(parsed), ct), CliJson.Shared.PagedResponseReleaseHealthSummary, Views.Releases, "releases");
        });
        return command;
    }

    private Command CreateReleaseView()
    {
        var id = new Argument<string>("release") { Description = "Id of the release, as in 'sigil release list', or its link" };
        var command = new Command("view", "Show a release with the issues it is most affected by") { id, _json };
        command.SetAction(async (parsed, ct) =>
        {
            using var api = Connect(parsed);
            var release = await api.GetReleaseAsync(ItemReference.Release(parsed.GetRequiredValue(id), api.Url), ct);
            if (parsed.GetValue(_json)) WriteJson(release, CliJson.Shared.ReleaseDetailResponse);
            else Views.Release(CreateScreen(), release);
        });
        return command;
    }

    // ── Shared ───────────────────────────────────────────────────────────────

    private SigilApi Connect(ParseResult parsed)
    {
        var chosen = parsed.GetValue(_url) ?? Variable(UrlVariable);
        var token = Variable(TokenVariable);

        // The file is not needed, and may not be readable, when the environment has everything
        var stored = chosen is null || token is null ? environment.Settings.Load() : null;
        if ((chosen ?? stored?.Url) is not { } address)
            throw new CliException($"Not connected to a server. Run 'sigil login', or set {UrlVariable} and {TokenVariable}.");

        var url = ParseUrl(address);

        // A token is only ever sent to the server it was entered for
        if (token is null && stored is not null && ParseUrl(stored.Url) == url) token = stored.Token;
        if (token is null)
            throw new CliException($"No API token for {url}. Run 'sigil login --url {url}', or set {TokenVariable}.");

        return new SigilApi(environment.Http, url, token.Trim());
    }

    private static Uri ParseUrl(string? address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            throw new CliException($"'{address}' is not the address of a server. It looks like https://sigil.example.com.");

        // Without the slash, a server under a path would lose the last part of it
        return new Uri(url.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }

    private async Task<int> ResolveProjectAsync(SigilApi api, ParseResult parsed, CancellationToken ct)
    {
        var chosen = parsed.GetValue(_project) ?? Variable(ProjectVariable);
        if (int.TryParse(chosen, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return id;

        var projects = await api.GetProjectsAsync(ct);
        if (chosen is null)
        {
            return projects.Count switch
            {
                1 => projects[0].Id,
                0 => throw new CliException("You have no access to any project."),
                _ => throw new CliException($"Choose a project with --project or {ProjectVariable}. 'sigil project list' shows them."),
            };
        }

        var named = projects.Where(p => string.Equals(p.Name, chosen, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count switch
        {
            1 => named[0].Id,
            0 => throw new CliException($"There is no project named '{chosen}'. 'sigil project list' shows those you can see."),
            _ => throw new CliException($"Several projects are named '{chosen}'. Use an id: {string.Join(", ", named.Select(p => p.Id))}."),
        };
    }

    private Query PageQuery(ParseResult parsed) =>
        new Query().Add("page", parsed.GetValue(_page)).Add("pageSize", parsed.GetValue(_limit));

    private Query ListQuery(ParseResult parsed) => PageQuery(parsed)
        .Add("search", string.Join(' ', parsed.GetValue(_search) ?? []))
        .Add("level", parsed.GetValue(_level))
        .Add("since", parsed.GetValue(_since))
        .Add("until", parsed.GetValue(_until))
        .Add("sortDesc", !parsed.GetValue(_ascending));

    private void WritePage<T>(ParseResult parsed, PagedResponse<T> page, JsonTypeInfo<PagedResponse<T>> type, Action<Screen, List<T>> view, string noun)
    {
        if (parsed.GetValue(_json))
        {
            WriteJson(page, type);
            return;
        }

        if (page.Items.Count > 0) view(CreateScreen(), page.Items);

        // Not part of the result, so it stays out of what another program reads
        if (page.TotalCount == 0)
            environment.Error.WriteLine($"No {noun} found.");
        else if (page.Items.Count == 0)
            environment.Error.WriteLine($"Page {page.Page} is past the last one, {page.TotalPages}.");
        else if (page.TotalPages > 1)
            environment.Error.WriteLine($"\nPage {page.Page} of {page.TotalPages}, {page.TotalCount} {noun} in total.");
    }

    private void WriteJson<T>(T value, JsonTypeInfo<T> type) => environment.Output.WriteLine(JsonSerializer.Serialize(value, type));

    private Screen CreateScreen() => new(environment.Output, environment.Width, environment.Time.GetUtcNow().UtcDateTime);

    private string? Variable(string name) => environment.Variable(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;
}
