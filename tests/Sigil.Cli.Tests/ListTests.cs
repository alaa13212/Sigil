using System.Net;
using System.Text.Json;

namespace Sigil.Cli.Tests;

public sealed class ListTests : IDisposable
{
    private const string Projects = """[{"id":1,"name":"Shop","platform":5,"apiKey":""},{"id":2,"name":"Twin","platform":13,"apiKey":""},{"id":3,"name":"twin","platform":0,"apiKey":""}]""";

    private readonly CliHarness _cli = new CliHarness()
        .Answer("/api/projects", Projects)
        .Answer("/api/projects/1/issues", Page(Issue(7, "Payment failed"), 1));

    public void Dispose() => _cli.Dispose();

    private static string Page(string items, int total) => $$"""{"items":[{{items}}],"totalCount":{{total}},"page":1,"pageSize":30}""";

    private static string Issue(int id, string title) =>
        $$"""{"id":{{id}},"title":{{JsonSerializer.Serialize(title)}},"exceptionType":"PaymentException","culprit":null,"status":0,"priority":2,"level":3,"firstSeen":"2026-03-01T00:00:00Z","lastSeen":"2026-03-10T09:00:00Z","occurrenceCount":42,"assignedToName":null}""";

    private string LastQuery => Uri.UnescapeDataString(_cli.Requests.Last().RequestUri!.Query);

    // ── Choosing the project ─────────────────────────────────────────────────

    [Theory]
    [InlineData("1")]
    [InlineData("shop")]
    public async Task Project_IsChosenByIdOrName(string project)
    {
        (await _cli.RunAsync("issue", "list", "--project", project)).Output.Should().Contain("Payment failed");
    }

    [Fact]
    public async Task Project_DefaultsToTheVariable()
    {
        _cli.Variables["SIGIL_PROJECT"] = "Shop";

        (await _cli.RunAsync("issues", "list")).Output.Should().Contain("Payment failed");
    }

    [Fact]
    public async Task Project_DefaultsToTheOnlyOne()
    {
        _cli.Answer("/api/projects", """[{"id":1,"name":"Shop","platform":5,"apiKey":""}]""");

        (await _cli.RunAsync("issue", "list")).Output.Should().Contain("Payment failed");
    }

    [Theory]
    [InlineData("twin", "Use an id: 2, 3")]
    [InlineData("nope", "no project named 'nope'")]
    public async Task Project_ThatIsNotClear_IsExplained(string project, string expected)
    {
        var (code, _, error) = await _cli.RunAsync("issue", "list", "-p", project);

        code.Should().Be(1);
        error.Should().Contain(expected);
    }

    [Fact]
    public async Task Project_IsNotGuessedAmongSeveral() =>
        (await _cli.RunAsync("issue", "list")).Error.Should().Contain("Choose a project");

    // ── Filters ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task IssueList_ShowsOpenIssuesByDefault()
    {
        await _cli.RunAsync("issue", "list", "-p", "1");

        LastQuery.Should().Be("?page=1&pageSize=30&sortDesc=true&status=Open&sortBy=LastSeen");
    }

    [Fact]
    public async Task IssueList_StatusAll_SendsNoStatus()
    {
        await _cli.RunAsync("issue", "list", "-p", "1", "--status", "all");

        LastQuery.Should().NotContain("status");
    }

    [Fact]
    public async Task IssueList_SendsTheSearchAndRange()
    {
        await _cli.RunAsync("issue", "list", "-p", "1", "environment:prod", "@timeout & retry", "--since", "24h", "--until", "2026-03-09");

        LastQuery.Should().Contain("search=environment:prod @timeout & retry")
            .And.Contain("since=2026-03-09T12:00:00.0000000Z")
            .And.Contain("until=2026-03-09T23:59:59.9999999Z");
        _cli.Requests.Last().RequestUri!.Query.Should().Contain("%26");
    }

    [Theory]
    [InlineData("--status", "closed", "Use one of: open, resolved, resolved-in-future, ignored, all.")]
    [InlineData("--since", "yesterday", "is not a time for --since")]
    [InlineData("--since", "2000000000w", "is not a time for --since")]
    [InlineData("--limit", "500", "--limit must be from 1 to 100.")]
    [InlineData("--page", "0", "--page must be at least 1.")]
    public async Task InvalidOption_IsExplainedWithoutARequest(string option, string value, string expected)
    {
        var (code, _, error) = await _cli.RunAsync("issue", "list", "-p", "1", option, value);

        code.Should().Be(1);
        error.Should().Contain(expected);
        _cli.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task EventList_RefusesAnIssueTogetherWithAProject() =>
        (await _cli.RunAsync("event", "list", "-p", "1", "-i", "2")).Error.Should().Contain("either --issue or --project");

    [Theory]
    [InlineData("30m", "2026-03-10T11:30:00Z")]
    [InlineData("2w", "2026-02-24T12:00:00Z")]
    [InlineData("2026-01-31", "2026-01-31T00:00:00Z")]
    [InlineData("2026-01-31T08:00", "2026-01-31T08:00:00Z")]
    [InlineData("2026-01-31T08:00+03:00", "2026-01-31T05:00:00Z")]
    public void ParseMoment_ReadsAgesAndDates(string text, string expected) =>
        OptionParsers.ParseMoment(text, CliHarness.Now, endOfDay: false).Should().Be(DateTimeOffset.Parse(expected));

    // ── Output ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Table_AlignsItsColumns()
    {
        var (_, output, error) = await _cli.RunAsync("issue", "list", "-p", "1");

        output.Should().Be("""
            ID  LEVEL  STATUS  PRIORITY  EVENTS  LAST SEEN  TITLE
            7   Error  Open    High      42      3h ago     PaymentException: Payment failed

            """.ReplaceLineEndings("\n"));
        error.Should().BeEmpty();
    }

    [Fact]
    public async Task Table_FitsTheTerminal()
    {
        _cli.Width = 80;
        _cli.Answer("/api/projects/1/issues", Page(Issue(7, string.Concat(Enumerable.Repeat("😀", 100))), 1));

        var (_, output, _) = await _cli.RunAsync("issue", "list", "-p", "1");

        output.Split('\n').Should().OnlyContain(line => line.Length < 80);
        output.Should().Contain("…");
        output.EnumerateRunes().Should().NotContain(System.Text.Rune.ReplacementChar);
    }

    [Fact]
    public async Task ControlSequencesOfAnEvent_DoNotReachTheTerminal()
    {
        _cli.Answer("/api/projects/1/issues", Page(Issue(7, "a\u001b[2J\u0007b\u009bc\u202Ed\nsecond"), 1));

        var (_, output, _) = await _cli.RunAsync("issue", "list", "-p", "1");
        var (_, json, _) = await _cli.RunAsync("issue", "list", "-p", "1", "--json");

        output.Should().Contain("a[2Jbcd");
        (output + json).Where(c => char.IsControl(c) && c != '\n' && c != '\r').Should().BeEmpty();
    }

    [Fact]
    public async Task Json_IsTheOnlyOutput_WithNamesAndReadableText()
    {
        _cli.Answer("/api/projects/1/issues", Page(Issue(7, "فشل الدفع"), 90));

        var (_, output, error) = await _cli.RunAsync("issue", "list", "-p", "1", "--json");

        output.Should().Contain("فشل الدفع");
        error.Should().BeEmpty();
        using var document = JsonDocument.Parse(output);
        document.RootElement.GetProperty("totalPages").GetInt32().Should().Be(3);
        var issue = document.RootElement.GetProperty("items")[0];
        issue.GetProperty("status").GetString().Should().Be("Open");
        issue.GetProperty("level").GetString().Should().Be("Error");
    }

    [Fact]
    public async Task ProjectList_LeavesOutTheIngestionKey() =>
        (await _cli.RunAsync("project", "list", "--json")).Output.Should().Contain("Shop").And.NotContain("apiKey");

    [Fact]
    public async Task MorePages_AreAnnouncedOutsideTheResult()
    {
        _cli.Answer("/api/projects/1/issues", Page(Issue(7, "x"), 90));

        var (_, output, error) = await _cli.RunAsync("issue", "list", "-p", "1");

        error.Should().Contain("Page 1 of 3, 90 issues in total.");
        output.Should().NotContain("Page");
    }

    [Fact]
    public async Task NoResults_IsNotAnError()
    {
        _cli.Answer("/api/projects/1/issues", Page("", 0));

        var (code, output, error) = await _cli.RunAsync("issue", "list", "-p", "1");

        code.Should().Be(0);
        output.Should().BeEmpty();
        error.Should().Contain("No issues found.");
    }

    [Fact]
    public async Task ReasonOfARefusedRequest_IsShown()
    {
        _cli.Answer("/api/projects/1/issues", """{"error":"Since must be before Until."}""", HttpStatusCode.BadRequest);

        (await _cli.RunAsync("issue", "list", "-p", "1")).Error.Should().Contain("Since must be before Until.");
    }
}
