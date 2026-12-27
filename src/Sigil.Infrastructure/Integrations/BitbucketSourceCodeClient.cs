using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Integrations;

internal class BitbucketSourceCodeClient(IHttpClientFactory httpClientFactory)
    : SourceCodeClientBase(httpClientFactory), ISourceCodeClient
{
    public ProviderType ProviderType => ProviderType.Bitbucket;

    protected override async Task<SourceContextLines?> GetSourceContextCoreAsync(
        ResolvedRepository repo, string filePath, int lineNumber, string? commitSha, int contextLines)
    {
        var @ref = commitSha ?? repo.DefaultBranch ?? "master";
        using var http = CreateHttpClient(repo.AccessToken);

        var resolvedPath = await ResolvePathAsync(http, repo, filePath, @ref);
        if (resolvedPath == null) return null;

        var url = $"https://api.bitbucket.org/2.0/repositories/{repo.RepositoryOwner}/{repo.RepositoryName}/src/{@ref}/{resolvedPath}";
        var response = await http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;

        var content = await response.Content.ReadAsStringAsync();
        return new SourceContextLines(
            SourceCodeClientHelper.ExtractContext(content, lineNumber, contextLines),
            resolvedPath);
    }

    public override async Task<CommitInfo?> GetCommitAsync(ResolvedRepository repo, string commitSha)
    {
        var url = $"https://api.bitbucket.org/2.0/repositories/{repo.RepositoryOwner}/{repo.RepositoryName}/commit/{commitSha}";

        using var http = CreateHttpClient(repo.AccessToken);
        var response = await http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;

        var commit = await response.Content.ReadFromJsonAsync<BitbucketCommit>();
        if (commit == null) return null;

        var commitUrl = $"https://bitbucket.org/{repo.RepositoryOwner}/{repo.RepositoryName}/commits/{commitSha}";
        return new CommitInfo(
            commitSha,
            commit.Message,
            commit.Author?.User?.DisplayName ?? commit.Author?.Raw,
            null,
            commit.Date,
            commitUrl);
    }

    public async Task<RepositoryChanges?> GetChangesAsync(ResolvedRepository repo, string from, string to)
    {
        using var http = CreateHttpClient(repo.AccessToken);
        var (source, destination) = (Uri.EscapeDataString(to), Uri.EscapeDataString(from));

        // Bitbucket names the newer one first
        var files = await GetPagesAsync<BitbucketDiff>(http, $"{GetRepositoryUrl(repo)}/diffstat/{source}..{destination}?pagelen={PageSize}");
        var commits = files is null ? null : await GetPagesAsync<BitbucketCommit>(http, $"{GetRepositoryUrl(repo)}/commits/{source}?exclude={destination}&pagelen={PageSize}");
        return commits is null ? null : new RepositoryChanges(
            files!.Select(f => (f.New ?? f.Old)?.Path).OfType<string>().ToList(),
            commits.Select(c => c.Hash).OfType<string>().ToHashSet());
    }

    public async Task<List<CommitInfo>> GetCommitsOfFileAsync(ResolvedRepository repo, string to, string path)
    {
        using var http = CreateHttpClient(repo.AccessToken);
        var page = await GetAsync<BitbucketPage<BitbucketCommit>>(http,
            $"{GetRepositoryUrl(repo)}/commits/{Uri.EscapeDataString(to)}?path={EscapePath(path)}&pagelen={PageSize}");
        return (page?.Values ?? []).Select(c => new CommitInfo(c.Hash ?? "", c.Message, c.Author?.User?.DisplayName ?? AuthorName(c.Author?.Raw), null, c.Date,
            $"https://bitbucket.org/{repo.RepositoryOwner}/{repo.RepositoryName}/commits/{c.Hash}")).ToList();
    }

    private static string GetRepositoryUrl(ResolvedRepository repo) =>
        $"https://api.bitbucket.org/2.0/repositories/{repo.RepositoryOwner}/{repo.RepositoryName}";

    /// <summary>The name in "Ada Lovelace &lt;ada@example.test&gt;".</summary>
    private static string? AuthorName(string? raw) => raw?.Split('<')[0].Trim() is { Length: > 0 } name ? name : raw;

    private static async Task<List<T>?> GetPagesAsync<T>(HttpClient http, string url)
    {
        var values = new List<T>();
        var next = (string?)url;
        for (var i = 0; next is not null && i < MaxPages; i++)
        {
            var page = await GetAsync<BitbucketPage<T>>(http, next);
            if (page is null) return null;

            values.AddRange(page.Values ?? []);
            next = page.Next;
        }

        return values;
    }

    private static async Task<string?> ResolvePathAsync(
        HttpClient http, ResolvedRepository repo, string filePath, string @ref)
    {
        var candidate = SourceCodeClientHelper.NormalizePath(filePath);

        var directUrl = $"https://api.bitbucket.org/2.0/repositories/{repo.RepositoryOwner}/{repo.RepositoryName}/src/{@ref}/{candidate}";
        var check = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, directUrl));
        if (check.IsSuccessStatusCode) return candidate;

        var allPaths = new List<string>();
        var listUrl = (string?)$"https://api.bitbucket.org/2.0/repositories/{repo.RepositoryOwner}/{repo.RepositoryName}/src/{@ref}/?pagelen=100&recursive=true&fields=values.path,values.type,next";

        while (listUrl != null)
        {
            var listResponse = await http.GetAsync(listUrl);
            if (!listResponse.IsSuccessStatusCode) break;

            var page = await listResponse.Content.ReadFromJsonAsync<BitbucketPage<BitbucketFileEntry>>();
            if (page?.Values != null)
                allPaths.AddRange(page.Values.Where(v => v.Type == "commit_file" && v.Path != null).Select(v => v.Path!));

            listUrl = page?.Next;
        }

        return allPaths.Count == 0 ? null : SourceCodeClientHelper.FindBestMatch(allPaths, candidate);
    }

    // Bitbucket uses App Passwords in "username:app_password" format
    private HttpClient CreateHttpClient(string token)
    {
        var http = CreateClient();
        var encoded = Convert.ToBase64String(Encoding.ASCII.GetBytes(token));
        http.DefaultRequestHeaders.Add("Authorization", $"Basic {encoded}");
        return http;
    }

    private record BitbucketCommit(
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("date")] DateTime? Date,
        [property: JsonPropertyName("author")] BitbucketAuthor? Author,
        [property: JsonPropertyName("hash")] string? Hash);

    private record BitbucketDiff(
        [property: JsonPropertyName("new")] BitbucketFileEntry? New,
        [property: JsonPropertyName("old")] BitbucketFileEntry? Old);

    private record BitbucketAuthor(
        [property: JsonPropertyName("raw")] string? Raw,
        [property: JsonPropertyName("user")] BitbucketUser? User);

    private record BitbucketUser(
        [property: JsonPropertyName("display_name")] string? DisplayName);

    private record BitbucketPage<T>(
        [property: JsonPropertyName("values")] List<T>? Values,
        [property: JsonPropertyName("next")] string? Next);

    private record BitbucketFileEntry(
        [property: JsonPropertyName("path")] string? Path,
        [property: JsonPropertyName("type")] string? Type);
}
