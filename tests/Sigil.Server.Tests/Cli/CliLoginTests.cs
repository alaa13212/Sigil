using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Cli;
using Sigil.Server.Tests.Access;

namespace Sigil.Server.Tests.Cli;

/// <summary>Signs <c>sigil</c> in against the real server, with the requests of the page in place of a browser.</summary>
[Collection(AccessCollection.Name)]
public sealed class CliLoginTests(SigilHost host) : IDisposable
{
    private readonly SettingsStore _settings = new(Path.Combine(Path.GetTempPath(), "sigil-cli-tests", Guid.NewGuid().ToString("N"), "config.json"));
    private Task _decision = Task.CompletedTask;

    public void Dispose()
    {
        var folder = Path.GetDirectoryName(_settings.Path)!;
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private async Task<(int Code, string Output, string Error)> RunAsync(bool approve, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        using var handler = host.CreateHandler();
        var app = new CliApp(new CliEnvironment
        {
            Output = output,
            Error = error,
            Http = handler,
            Settings = _settings,
            Variable = _ => null,
            Prompt = (_, _) => throw new InvalidOperationException("Nothing should be asked."),
            OpenBrowser = page => _decision = DecideAsync(page, approve),
            MachineName = "laptop",
        });
        var code = await app.RunAsync(args);
        await _decision;
        return (code, output.ToString(), error.ToString());
    }

    private async Task DecideAsync(Uri page, bool approve)
    {
        page.AbsolutePath.Should().Be("/cli/login");
        var code = page.Query["?code=".Length..];

        var login = await host.Client(Caller.Member).GetFromJsonAsync<PendingCliLogin>($"api/cli-login/{code}");
        login.Should().Be(new PendingCliLogin(code, "laptop"));

        (await host.Client(Caller.Member).PostAsJsonAsync("api/cli-login/decision", new DecideCliLoginRequest(code, approve)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ApprovedLogin_ReadsAsTheApprover_UntilLogout()
    {
        var (code, _, error) = await RunAsync(true, "login", "--url", "http://localhost");
        code.Should().Be(0, error);
        var token = _settings.Load()!.Token;
        (await RunAsync(true, "status")).Output.Should().Contain("member@example.test");

        (await RunAsync(true, "logout")).Error.Should().Contain("revoked");

        using var scope = host.Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IApiTokenService>();
        (await tokens.AuthenticateAsync(token)).Should().BeNull();
        (await tokens.ListAsync(host.UserId(Caller.Member))).Should().Contain(t => t.Name == "Sigil CLI on laptop" && t.ExpiresAt != null);
    }

    [Fact]
    public async Task RefusedLogin_StoresNothing()
    {
        var (code, _, error) = await RunAsync(false, "login", "--url", "http://localhost");

        code.Should().Be(1);
        error.Should().Contain("refused");
        _settings.Load().Should().BeNull();
    }

    [Fact]
    public async Task ApiToken_CannotApproveALogin()
    {
        using var client = await host.TokenClientAsync(Caller.Member);
        var login = await (await client.PostAsJsonAsync("api/cli-login", new StartCliLoginRequest("laptop"))).Content.ReadFromJsonAsync<StartCliLoginResponse>();

        (await client.GetAsync($"api/cli-login/{login!.UserCode}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("api/cli-login/decision", new DecideCliLoginRequest(login.UserCode, true))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>How <c>sigil login</c> recognizes a server from before it could sign in through the browser.</summary>
    [Fact]
    public async Task UnknownEndpoint_RefusesTheMethod() =>
        (await host.Client(Caller.Anonymous).PostAsJsonAsync("api/no-such-endpoint", new StartCliLoginRequest("laptop"))).StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
}
