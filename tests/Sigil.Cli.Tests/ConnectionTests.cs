using System.Net;

namespace Sigil.Cli.Tests;

public sealed class ConnectionTests : IDisposable
{
    private const string Me = """{"id":"11111111-1111-1111-1111-111111111111","email":"me@sigil.test","displayName":null,"createdAt":"2026-01-01T00:00:00Z","lastLogin":null,"roles":[]}""";

    private readonly CliHarness _cli = new CliHarness().Answer("/api/account/me", Me);

    public void Dispose() => _cli.Dispose();

    [Fact]
    public async Task Login_StoresTheServerAndTokenForLaterCommands()
    {
        _cli.Variables.Clear();
        _cli.Type("https://sigil.test", "secret");

        (await _cli.RunAsync("login")).Code.Should().Be(0);
        var status = await _cli.RunAsync("status");

        status.Output.Should().Contain("https://sigil.test/").And.Contain("me@sigil.test");
        _cli.Requests.Should().OnlyContain(r => r.Headers.GetValues("Authorization").Single() == "Bearer secret");
    }

    [Fact]
    public async Task Login_WithARefusedToken_StoresNothing()
    {
        _cli.Answer("/api/account/me", "", HttpStatusCode.Unauthorized).Type("secret");

        var (code, _, error) = await _cli.RunAsync("login");

        code.Should().Be(1);
        error.Should().Contain("did not accept the API token");
        _cli.Settings.Load().Should().BeNull();
    }

    [Fact]
    public async Task Login_ReplacesTheEarlierOne_AndOnlyTheOwnerCanReadIt()
    {
        _cli.Settings.Save(new Settings("https://old.test/", "old"));
        _cli.Type("new");

        await _cli.RunAsync("login");

        _cli.Settings.Load().Should().Be(new Settings("https://sigil.test/", "new"));
        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(_cli.Settings.Path).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Theory]
    [InlineData("http://sigil.test", true)]
    [InlineData("http://localhost:8080", false)]
    [InlineData("https://sigil.test", false)]
    public async Task Login_WarnsWhenTheTokenCanBeReadOnTheWay(string url, bool warns)
    {
        _cli.Type("secret");

        var (_, _, error) = await _cli.RunAsync("login", "--url", url);

        error.Contains("not encrypted").Should().Be(warns);
    }

    [Fact]
    public async Task Logout_ForgetsTheToken()
    {
        _cli.Settings.Save(new Settings("https://sigil.test/", "secret"));

        (await _cli.RunAsync("logout")).Code.Should().Be(0);

        _cli.Settings.Load().Should().BeNull();
    }

    [Fact]
    public async Task StoredToken_IsNotSentToAnotherServer()
    {
        _cli.Variables.Clear();
        _cli.Settings.Save(new Settings("https://sigil.test/", "secret"));

        var (code, _, error) = await _cli.RunAsync("status", "--url", "https://other.test");

        code.Should().Be(1);
        error.Should().Contain("No API token for https://other.test/");
        _cli.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Environment_TakesPrecedenceOverTheStoredLogin()
    {
        _cli.Settings.Save(new Settings("https://old.test/", "old"));

        await _cli.RunAsync("status");

        var request = _cli.Requests.Single();
        request.RequestUri!.Host.Should().Be("sigil.test");
        request.Headers.GetValues("Authorization").Single().Should().Be("Bearer token");
    }

    [Fact]
    public async Task ServerUnderAPath_KeepsThePath()
    {
        _cli.Answer("/errors/api/account/me", Me);

        (await _cli.RunAsync("status", "--url", "https://sigil.test/errors")).Code.Should().Be(0);
    }

    [Theory]
    [InlineData("sigil.test")]
    [InlineData("ftp://sigil.test")]
    public async Task InvalidAddress_IsExplained(string url)
    {
        var (code, _, error) = await _cli.RunAsync("status", "--url", url);

        code.Should().Be(1);
        error.Should().Contain("is not the address of a server");
    }

    [Fact]
    public async Task WithoutAConnection_TellsHowToConnect()
    {
        _cli.Variables.Clear();

        (await _cli.RunAsync("status")).Error.Should().Contain("sigil login");
    }

    [Fact]
    public async Task TokenWithALineBreak_IsRefusedWithoutRepeatingIt()
    {
        _cli.Variables["SIGIL_TOKEN"] = "sec\nret";

        var (code, _, error) = await _cli.RunAsync("status");

        code.Should().Be(1);
        error.Should().NotContain("ret\n").And.Contain("API token has characters");
    }

    [Fact]
    public async Task Redirect_IsReportedWithItsTarget()
    {
        _cli.Answer("/api/account/me", () => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("https://new.test/api/account/me") } });

        (await _cli.RunAsync("status")).Error.Should().Contain("redirects to https://new.test/");
    }

    [Fact]
    public async Task AnswerOfAnotherWebsite_IsExplained()
    {
        _cli.Answer("/api/account/me", "<html></html>");

        (await _cli.RunAsync("status")).Error.Should().Contain("did not answer like a Sigil server");
    }

    [Fact]
    public async Task UnreachableServer_IsExplained()
    {
        _cli.Answer("/api/account/me", () => throw new HttpRequestException("refused"));

        var (code, _, error) = await _cli.RunAsync("status");

        code.Should().Be(1);
        error.Should().Contain("Cannot reach https://sigil.test/: refused");
    }

    [Fact]
    public async Task ServerError_IsReportedWithItsCode()
    {
        _cli.Answer("/api/account/me", "", HttpStatusCode.BadGateway);

        (await _cli.RunAsync("status")).Error.Should().Contain("502");
    }
}
