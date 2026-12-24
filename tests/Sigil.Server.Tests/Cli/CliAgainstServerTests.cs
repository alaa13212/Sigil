using System.Text.Json;
using Sigil.Cli;
using Sigil.Server.Tests.Access;

namespace Sigil.Server.Tests.Cli;

/// <summary>Runs the commands of <c>sigil</c> against the real server, so a change of the API that breaks them fails here.</summary>
[Collection(AccessCollection.Name)]
public class CliAgainstServerTests(SigilHost host)
{
    private async Task<(int Code, string Output, string Error)> RunAsync(Caller caller, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var token = await host.CreateTokenAsync(caller);
        using var handler = host.CreateHandler();
        var app = new CliApp(new CliEnvironment
        {
            Output = output,
            Error = error,
            Http = handler,
            Settings = new SettingsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "config.json")),
            Variable = name => name switch { "SIGIL_URL" => "http://localhost", "SIGIL_TOKEN" => token, _ => null },
            Prompt = (_, _) => throw new InvalidOperationException("Nothing should be asked."),
            OpenBrowser = _ => throw new InvalidOperationException("No page should be opened."),
        });
        return (await app.RunAsync(args), output.ToString(), error.ToString());
    }

    private async Task<string> ReadAsync(params string[] args)
    {
        var (code, output, error) = await RunAsync(Caller.Member, args);
        code.Should().Be(0, error);
        return output;
    }

    private Task<Scene> SceneAsync() => Scene.CreateAsync(host, host.TeamId);

    [Fact]
    public async Task Status_NamesTheOwnerOfTheToken() =>
        (await ReadAsync("status")).Should().Contain("member@example.test");

    [Fact]
    public async Task Lists_ShowWhatTheProjectHolds()
    {
        var scene = await SceneAsync();

        (await ReadAsync("project", "list")).Should().Contain(scene.Marker);
        (await ReadAsync("issue", "list", "-p", scene.Marker)).Should().Contain($"{scene.Marker} first").And.Contain($"{scene.Marker} second");
        (await ReadAsync("event", "list", "-p", scene.Marker)).Should().Contain(scene.EventId.ToString());
        Ids(await ReadAsync("event", "list", "-i", scene.IssueId.ToString(), "--json")).Should().Equal((int)scene.EventId);
        (await ReadAsync("release", "list", "-p", scene.Marker)).Should().Contain(scene.ReleaseId.ToString());
    }

    [Fact]
    public async Task Views_ShowTheItem()
    {
        var scene = await SceneAsync();

        (await ReadAsync("issue", "view", scene.IssueId.ToString())).Should().Contain($"{scene.Marker} first").And.Contain($"Example event {scene.EventId}");
        (await ReadAsync("issue", "view", scene.MergedIssueId.ToString())).Should().Contain("Merged with");
        (await ReadAsync("event", "view", scene.EventId.ToString())).Should().Contain($"{scene.Marker} first");
        (await ReadAsync("release", "view", scene.ReleaseId.ToString())).Should().Contain(scene.Marker);
    }

    [Fact]
    public async Task IssueList_PassesEveryFilterInAFormTheServerReads()
    {
        var scene = await SceneAsync();
        string[] matching = ["issue", "list", "-p", scene.Marker, "--json", "--status", "open", "--level", "error", "--priority", "low",
            "--since", "1h", "--until", DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd"), "--sort", "events", "--asc", "--limit", "5", $"key-{scene.Marker}:{scene.Marker}", "first"];

        Ids(await ReadAsync(matching)).Should().Equal(scene.IssueId);
        Ids(await ReadAsync("issue", "list", "-p", scene.Marker, "--json", "--level", "fatal")).Should().BeEmpty();
        Ids(await ReadAsync("issue", "list", "-p", scene.Marker, "--json", "--status", "resolved")).Should().BeEmpty();
        Ids(await ReadAsync("issue", "list", "-p", scene.Marker, "--json", "--until", "1h")).Should().BeEmpty();
        Ids(await ReadAsync("event", "list", "-p", scene.Marker, "--json", "--since", "1h", "first")).Should().Equal((int)scene.EventId);
    }

    [Fact]
    public async Task Json_NamesTheValuesTheServerSendsAsNumbers()
    {
        var scene = await SceneAsync();

        using var document = JsonDocument.Parse(await ReadAsync("issue", "view", scene.IssueId.ToString(), "--json"));

        document.RootElement.GetProperty("issue").GetProperty("status").GetString().Should().Be("Open");
        document.RootElement.GetProperty("event").GetProperty("platform").GetString().Should().Be("CSharp");
    }

    [Fact]
    public async Task ItemOfAnotherTeam_IsReportedAsMissing()
    {
        var scene = await SceneAsync();

        foreach (var args in new[] { new[] { "issue", "view", $"{scene.IssueId}" }, ["event", "view", $"{scene.EventId}"], ["release", "view", $"{scene.ReleaseId}"], ["issue", "list", "-p", $"{scene.ProjectId}"] })
        {
            var (code, output, error) = await RunAsync(Caller.OtherTeam, args);
            code.Should().Be(1);
            output.Should().BeEmpty();
            error.Should().Contain("does not exist, or you have no access to it");
        }
    }

    private static int[] Ids(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();
    }
}
