using System.Net;

namespace Sigil.Cli.Tests;

public sealed class BrowserLoginTests : IDisposable
{
    private const string Me = """{"id":"11111111-1111-1111-1111-111111111111","email":"me@sigil.test","displayName":null,"createdAt":"2026-01-01T00:00:00Z","lastLogin":null,"roles":[]}""";
    private const string Started = """{"deviceCode":"device","userCode":"BCDF-GHJK","expiresIn":600,"interval":2}""";

    // The server sends an enum as a number
    private const string Pending = """{"status":0,"token":null,"expiresAt":null}""";
    private const string Approved = """{"status":1,"token":"fresh","expiresAt":"2026-06-08T12:00:00Z"}""";
    private const string Denied = """{"status":2,"token":null,"expiresAt":null}""";
    private const string Expired = """{"status":3,"token":null,"expiresAt":null}""";

    private readonly CliHarness _cli = new CliHarness { InputRedirected = false }
        .Answer("/api/account/me", Me)
        .Answer("/api/cli-login", Started)
        .Answer("/api/cli-login/revoke", () => new HttpResponseMessage(HttpStatusCode.NoContent));

    public BrowserLoginTests() => _cli.Variables.Remove("SIGIL_TOKEN");

    public void Dispose() => _cli.Dispose();

    private void AnswerInTurn(params string[] answers)
    {
        var queue = new Queue<string>(answers);
        _cli.Answer("/api/cli-login/token", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(queue.Dequeue()) });
    }

    private IEnumerable<string> Revoked() => _cli.Requests.Zip(_cli.Bodies)
        .Where(r => r.First.RequestUri!.AbsolutePath == "/api/cli-login/revoke")
        .Select(r => r.Second);

    [Fact]
    public async Task Login_OpensThePageAndWaitsForTheApproval()
    {
        AnswerInTurn(Pending, Pending, Approved);

        var (code, _, error) = await _cli.RunAsync("login");

        code.Should().Be(0, error);
        _cli.Opened.Should().Equal(new Uri("https://sigil.test/cli/login?code=BCDF-GHJK"));
        error.Should().Contain("https://sigil.test/cli/login?code=BCDF-GHJK").And.Contain("me@sigil.test").And.NotContain("fresh");
        _cli.Settings.Load().Should().Be(new Settings("https://sigil.test/", "fresh", FromBrowser: true));
        _cli.Bodies[0].Should().Contain("laptop");
        (await _cli.RunAsync("status")).Code.Should().Be(0);
    }

    [Fact]
    public async Task Login_WithNoBrowser_OnlyShowsTheAddress()
    {
        AnswerInTurn(Approved);

        var (code, _, error) = await _cli.RunAsync("login", "--no-browser");

        code.Should().Be(0);
        _cli.Opened.Should().BeEmpty();
        error.Should().Contain("https://sigil.test/cli/login?code=BCDF-GHJK");
    }

    [Theory]
    [InlineData(Denied, "refused")]
    [InlineData(Expired, "not approved in time")]
    public async Task Login_WithoutAnApproval_KeepsTheEarlierOne(string answer, string message)
    {
        var earlier = new Settings("https://sigil.test/", "old", FromBrowser: true);
        _cli.Settings.Save(earlier);
        AnswerInTurn(Pending, answer);

        var (code, _, error) = await _cli.RunAsync("login");

        code.Should().Be(1);
        error.Should().Contain(message);
        _cli.Settings.Load().Should().Be(earlier);
        Revoked().Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    public async Task Login_OnAServerWithoutIt_AsksForAToken(HttpStatusCode status)
    {
        _cli.Answer("/api/cli-login", "", status).Type("typed");

        var (code, _, error) = await _cli.RunAsync("login");

        code.Should().Be(0);
        error.Should().Contain("too old");
        _cli.Settings.Load().Should().Be(new Settings("https://sigil.test/", "typed"));
    }

    [Fact]
    public async Task Login_WithToken_DoesNotUseTheBrowser()
    {
        _cli.Type("typed");

        (await _cli.RunAsync("login", "--with-token")).Code.Should().Be(0);

        _cli.Requests.Should().ContainSingle();
        _cli.Settings.Load()!.Token.Should().Be("typed");
    }

    [Fact]
    public async Task Login_AgainWithoutAnAddress_OffersTheLastServer()
    {
        _cli.Variables.Clear();
        _cli.Settings.Save(new Settings("https://sigil.test/", "old"));
        _cli.Type("");
        AnswerInTurn(Approved);

        (await _cli.RunAsync("login")).Code.Should().Be(0);

        _cli.Settings.Load()!.Url.Should().Be("https://sigil.test/");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_RevokesTheReplacedTokenOnlyIfALoginMadeIt(bool fromBrowser)
    {
        _cli.Settings.Save(new Settings("https://sigil.test/", "old", fromBrowser));
        AnswerInTurn(Approved);

        await _cli.RunAsync("login");

        Revoked().Count(body => body.Contains("old")).Should().Be(fromBrowser ? 1 : 0);
        Revoked().Should().NotContain(body => body.Contains("fresh"));
    }

    [Fact]
    public async Task Login_WarnsWhenTheEnvironmentOverridesIt()
    {
        _cli.Variables["SIGIL_TOKEN"] = "token";
        AnswerInTurn(Approved);

        (await _cli.RunAsync("login")).Error.Should().Contain("SIGIL_TOKEN is set");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Logout_RevokesTheTokenOnlyIfALoginMadeIt(bool fromBrowser)
    {
        _cli.Settings.Save(new Settings("https://sigil.test/", "old", fromBrowser));

        var (code, _, error) = await _cli.RunAsync("logout");

        code.Should().Be(0);
        Revoked().Should().HaveCount(fromBrowser ? 1 : 0);
        error.Contains("still works").Should().Be(!fromBrowser);
        _cli.Settings.Load().Should().BeNull();
    }

    [Fact]
    public async Task Logout_WhenTheServerIsGone_StillForgetsTheTokenAndSaysItWorks()
    {
        _cli.Settings.Save(new Settings("https://sigil.test/", "old", FromBrowser: true));
        _cli.Answer("/api/cli-login/revoke", () => throw new HttpRequestException("refused"));

        var (code, _, error) = await _cli.RunAsync("logout");

        code.Should().Be(0);
        error.Should().Contain("still works");
        _cli.Settings.Load().Should().BeNull();
    }
}
