namespace Sigil.Cli.Tests;

public sealed class ViewTests : IDisposable
{
    private const string Issue = """
        {"id":7,"projectId":1,"title":"Payment {int} failed","exceptionType":"PaymentException","culprit":"Shop.Pay","fingerprint":"f",
         "status":0,"priority":1,"level":3,"firstSeen":"2026-03-01T00:00:00Z","lastSeen":"2026-03-10T09:00:00Z","occurrenceCount":42,
         "assignedToName":null,"assignedToId":null,"resolvedByName":null,"resolvedAt":null,
         "tags":[{"key":"environment","values":[{"value":"production","count":40},{"value":"staging","count":2}],"totalCount":42}],
         "suggestedEvent":{"id":99,"eventId":"abc","message":"Payment 5 failed","level":3,"timestamp":"2026-03-10T09:00:00Z","release":"1.0"},
         "firstRelease":"1.0","lastRelease":"1.1"}
        """;

    private const string Event = """
        {"id":99,"eventId":"abc","issueId":7,"message":"Payment 5 failed\nsecond line","exceptionType":"PaymentException","culprit":"Shop.Pay","level":3,
         "timestamp":"2026-03-10T09:00:00Z","platform":5,"release":"1.0","environment":"production",
         "user":{"username":null,"email":"buyer@example.test","ipAddress":null,"identifier":null,"extra":null},
         "stackFrames":[
           {"function":"Pay","filename":"Shop.cs","lineNumber":12,"columnNumber":null,"module":"Shop","inApp":true,"contextLine":"    throw new PaymentException();"},
           {"function":"Run","filename":null,"lineNumber":null,"columnNumber":null,"module":"Lib","inApp":false},
           {"function":"Go","filename":null,"lineNumber":null,"columnNumber":null,"module":"Lib","inApp":false}],
         "tags":[{"key":"os","value":"linux"}],"extra":{"order":"5"},
         "exceptions":[{"type":"PaymentException","value":"x","module":null,"isPrimary":true,"isSynthetic":false,"stackFrames":[]},
                       {"type":"IOException","value":"Broken pipe","module":null,"isPrimary":false,"isSynthetic":false,"stackFrames":[]}],
         "request":{"method":"POST","url":"https://shop.test/pay?x=1","queryString":null,"headers":[],"body":null}}
        """;

    private const string Breadcrumbs = """
        [{"timestamp":"2026-03-10T08:59:59Z","category":"http","message":null,"level":null,"type":null,"data":{"url":"/pay","status":500}},
         {"timestamp":"2026-03-10T08:59:58Z","category":"ui","message":"Clicked pay","level":null,"type":null,"data":null}]
        """;

    private readonly CliHarness _cli = new CliHarness()
        .Answer("/api/issues/7", Issue)
        .Answer("/api/events/99", Event)
        .Answer("/api/events/99/breadcrumbs", Breadcrumbs);

    public void Dispose() => _cli.Dispose();

    [Fact]
    public async Task Issue_ShowsItsFactsAndAnExample()
    {
        var (code, output, _) = await _cli.RunAsync("issue", "view", "7");

        code.Should().Be(0);
        output.Should().Contain("https://sigil.test/projects/1/issues/7")
            .And.Contain("environment: production (40), staging (2)")
            .And.Contain("2026-03-10 09:00:00 UTC (3h ago)")
            .And.Contain("Example event 99")
            .And.Contain("at Shop.Pay in Shop.cs:12\n      > throw new PaymentException();");
    }

    [Fact]
    public async Task Issue_WhoseExampleIsNoLongerStored_IsStillShown()
    {
        _cli.Answer("/api/events/99", () => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));

        var (code, output, _) = await _cli.RunAsync("issue", "view", "7");

        code.Should().Be(0);
        output.Should().Contain("PaymentException").And.NotContain("Example event");
    }

    [Fact]
    public async Task Event_ShowsWhatLedToIt()
    {
        var (_, output, _) = await _cli.RunAsync("event", "view", "99");

        output.Should().Contain("  Payment 5 failed\n  second line\n")
            .And.Contain("POST /pay")
            .And.Contain("buyer@example.test")
            .And.Contain("  order: 5")
            .And.Contain("  08:59:58 [ui] Clicked pay\n  08:59:59 [http] url=/pay status=500\n");
    }

    [Fact]
    public async Task LibraryFrames_AreCountedUntilAskedFor()
    {
        (await _cli.RunAsync("event", "view", "99")).Output.Should().Contain("… 2 library frames").And.NotContain("Lib.Run");
        (await _cli.RunAsync("event", "view", "99", "--all-frames")).Output.Should().Contain("at Lib.Run").And.NotContain("library frames");
    }

    [Fact]
    public async Task RelatedException_IsNamedEvenWithoutAStackTrace() =>
        (await _cli.RunAsync("event", "view", "99")).Output.Should().Contain("IOException: Broken pipe");

    [Fact]
    public async Task Event_AsJson_KeepsTheDataOfBreadcrumbs() =>
        (await _cli.RunAsync("event", "view", "99", "--json")).Output.Should().Contain("\"status\": 500").And.Contain("\"platform\": \"CSharp\"");

    // ── Links ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("https://sigil.test/projects/1/issues/7")]
    [InlineData("http://SIGIL.test/projects/1/issues/7/?tab=Events#top")]
    public async Task Issue_IsFoundByItsLink(string link) =>
        (await _cli.RunAsync("issue", "view", link)).Output.Should().Contain("Example event 99");

    [Fact]
    public async Task Issue_ShowsTheEventOfTheLink()
    {
        _cli.Answer("/api/events/50", Event.Replace("\"id\":99", "\"id\":50"));

        var (_, output, _) = await _cli.RunAsync("issue", "view", "https://sigil.test/projects/1/issues/7?tab=SuggestedEvent&event=50");

        output.Should().Contain("\nEvent 50, ").And.NotContain("Example event");
    }

    [Fact]
    public async Task Issue_TellsWhenTheEventOfTheLinkIsGone()
    {
        var (code, output, error) = await _cli.RunAsync("issue", "view", "https://sigil.test/projects/1/issues/7?event=51");

        code.Should().Be(0);
        output.Should().Contain("PaymentException").And.NotContain("Stack trace");
        error.Should().Contain("event 51 of the link is no longer stored");
    }

    [Fact]
    public async Task Event_IsFoundByItsLink() =>
        (await _cli.RunAsync("event", "view", "https://sigil.test/projects/1/issues/7?tab=SuggestedEvent&event=99")).Output.Should().Contain("SDK event id: abc");

    [Fact]
    public async Task EventList_TakesTheLinkOfAnIssue()
    {
        _cli.Answer("/api/issues/7/events", """{"items":[],"totalCount":0,"page":1,"pageSize":30}""");

        (await _cli.RunAsync("event", "list", "--issue", "https://sigil.test/projects/1/issues/7")).Code.Should().Be(0);
    }

    [Fact]
    public async Task Link_WorksForAServerUnderAPath()
    {
        _cli.Variables["SIGIL_URL"] = "https://sigil.test/errors";
        _cli.Answer("/errors/api/issues/7", Issue);

        (await _cli.RunAsync("issue", "view", "https://sigil.test/errors/projects/1/issues/7")).Code.Should().Be(0);
    }

    [Theory]
    [InlineData("issue", "https://other.test/projects/1/issues/7", "you are connected to https://sigil.test/")]
    [InlineData("issue", "https://sigil.test:8443/projects/1/issues/7", "you are connected to https://sigil.test/")]
    [InlineData("issue", "https://sigil.test/projects/1/releases/7", "is not a link to an issue")]
    [InlineData("issue", "https://sigil.test/shared/11111111-1111-1111-1111-111111111111", "is not a link to an issue")]
    [InlineData("issue", "seven", "neither the id of an issue nor a link")]
    [InlineData("issue", "99999999999", "too large")]
    [InlineData("event", "https://sigil.test/projects/1/issues/7", "use 'sigil issue view'")]
    [InlineData("release", "https://sigil.test/projects/1/issues/7", "is not a link to a release")]
    public async Task ReferenceThatDoesNotFit_IsExplainedWithoutARequest(string noun, string reference, string expected)
    {
        var (code, _, error) = await _cli.RunAsync(noun, "view", reference);

        code.Should().Be(1);
        error.Should().Contain(expected);
        _cli.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task MissingItem_IsExplained()
    {
        var (code, output, error) = await _cli.RunAsync("issue", "view", "8");

        code.Should().Be(1);
        output.Should().BeEmpty();
        error.Should().Be("error: Issue 8 does not exist, or you have no access to it.\n");
    }
}
