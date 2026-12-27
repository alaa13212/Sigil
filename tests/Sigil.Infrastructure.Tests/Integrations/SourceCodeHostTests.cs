using System.Net;
using System.Text;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Integrations;

namespace Sigil.Infrastructure.Tests.Integrations;

/// <summary>What each host is asked to compare two releases. The answers are cut from real ones.</summary>
public class SourceCodeHostTests
{
    [Fact]
    public async Task GitHub_ReadsAllPagesOfAComparison()
    {
        string many = string.Join(',', Enumerable.Range(0, 100).Select(i => $$"""{"sha":"s{{i}}"}"""));
        var (client, asked) = Create(f => new GitHubSourceCodeClient(f), url => url switch
        {
            "https://api.github.com/repos/acme/shop/compare/v1...v2?per_page=100&page=1" => $$"""{"commits":[{{many}}],"files":[{"filename":"src/a.cs"}]}""",
            "https://api.github.com/repos/acme/shop/compare/v1...v2?per_page=100&page=2" => """{"commits":[{"sha":"last"}],"files":[]}""",
            "https://api.github.com/repos/acme/shop/commits?sha=v2&path=src%2Fa.cs&per_page=100" =>
                """[{"sha":"last","commit":{"message":"Fix it\n\nBody","author":{"name":"Ada","email":"ada@example.test","date":"2026-02-07T15:54:21Z"}}}]""",
            _ => null,
        });
        var repository = Repository("https://github.com", ProviderType.GitHub);

        var changes = await client.GetChangesAsync(repository, "v1", "v2");
        var commits = await client.GetCommitsOfFileAsync(repository, "v2", "src/a.cs");

        changes!.Files.Should().Equal("src/a.cs");
        changes.CommitShas.Should().HaveCount(101);
        commits.Should().Equal(new CommitInfo("last", "Fix it\n\nBody", "Ada", "ada@example.test", new DateTime(2026, 2, 7, 15, 54, 21, DateTimeKind.Utc), "https://github.com/acme/shop/commit/last"));
        asked.Should().HaveCount(3);
    }

    [Fact]
    public async Task GitLab_ComparesAndListsTheCommitsOfAFile()
    {
        var (client, _) = Create(f => new GitLabSourceCodeClient(f), url => url switch
        {
            "https://gitlab.example.test/api/v4/projects/acme%2Fshop/repository/compare?from=v1&to=v2" => """{"commits":[{"id":"c1"}],"diffs":[{"old_path":"src/old.cs","new_path":"src/a.cs"}]}""",
            "https://gitlab.example.test/api/v4/projects/acme%2Fshop/repository/commits?ref_name=v2&path=src%2Fa.cs&per_page=100" => """[{"id":"c1","title":"Fix it","author_name":"Ada"}]""",
            _ => null,
        });
        var repository = Repository("https://gitlab.example.test", ProviderType.GitLab);

        var changes = await client.GetChangesAsync(repository, "v1", "v2");
        changes!.Files.Should().Equal("src/a.cs");
        changes.CommitShas.Should().Equal("c1");
        (await client.GetCommitsOfFileAsync(repository, "v2", "src/a.cs")).Should().ContainSingle(c => c.Sha == "c1" && c.AuthorName == "Ada" && c.Url == "https://gitlab.example.test/acme/shop/-/commit/c1");
    }

    [Fact]
    public async Task Bitbucket_ComparesTheNewerWithTheOlder()
    {
        const string api = "https://api.bitbucket.org/2.0/repositories/acme/shop";
        var (client, _) = Create(f => new BitbucketSourceCodeClient(f), url => url switch
        {
            api + "/diffstat/v2..v1?pagelen=100" => $$$"""{"values":[{"new":{"path":"src/a.cs"},"old":{"path":"src/old.cs"}}],"next":"{{{api}}}/diffstat/v2..v1?pagelen=100&page=2"}""",
            api + "/diffstat/v2..v1?pagelen=100&page=2" => """{"values":[{"new":null,"old":{"path":"src/gone.cs"}}]}""",
            api + "/commits/v2?exclude=v1&pagelen=100" => """{"values":[{"hash":"c1"}]}""",
            api + "/commits/v2?path=src/a.cs&pagelen=100" => """{"values":[{"hash":"c1","message":"Fix it","author":{"raw":"Ada <ada@example.test>"}}]}""",
            _ => null,
        });
        var repository = Repository("https://bitbucket.org", ProviderType.Bitbucket);

        var changes = await client.GetChangesAsync(repository, "v1", "v2");
        changes!.Files.Should().Equal("src/a.cs", "src/gone.cs");
        changes.CommitShas.Should().Equal("c1");
        (await client.GetCommitsOfFileAsync(repository, "v2", "src/a.cs")).Should().ContainSingle(c => c.Sha == "c1" && c.AuthorName == "Ada");
    }

    [Fact]
    public async Task UnknownRelease_CannotBeCompared()
    {
        var (client, _) = Create(f => new GitHubSourceCodeClient(f), _ => null);

        (await client.GetChangesAsync(Repository("https://github.com", ProviderType.GitHub), "v1", "v2")).Should().BeNull();
    }

    private static ResolvedRepository Repository(string url, ProviderType type) => new("acme", "shop", null, url, "token", type);

    private static (ISourceCodeClient Client, List<string> Asked) Create(Func<IHttpClientFactory, ISourceCodeClient> create, Func<string, string?> answer)
    {
        var asked = new List<string>();
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new Host(asked, answer)));
        return (create(factory), asked);
    }

    private sealed class Host(List<string> asked, Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            asked.Add(url);
            return Task.FromResult(answer(url) is { } json
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
