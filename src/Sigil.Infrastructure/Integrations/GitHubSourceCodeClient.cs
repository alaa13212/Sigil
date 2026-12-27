using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Integrations;

internal class GitHubSourceCodeClient(IHttpClientFactory httpClientFactory)
    : SourceCodeClientBase(httpClientFactory), ISourceCodeClient
{
    public ProviderType ProviderType => ProviderType.GitHub;

    protected override async Task<SourceContextLines?> GetSourceContextCoreAsync(
        ResolvedRepository repo, string filePath, int lineNumber, string? commitSha, int contextLines)
    {
        var baseApi = GetBaseApiUrl(repo.BaseUrl);
        using var http = CreateHttpClient(repo.AccessToken);

        var resolvedPath = await ResolvePathAsync(http, baseApi, repo, filePath, commitSha);
        if (resolvedPath == null) return null;

        var url = $"{baseApi}/repos/{repo.RepositoryOwner}/{repo.RepositoryName}/contents/{resolvedPath}";
        if (commitSha != null) url += $"?ref={commitSha}";

        var response = await http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;

        var content = await response.Content.ReadFromJsonAsync<GitHubFileContent>();
        if (content?.Content == null) return null;

        var decoded = System.Text.Encoding.UTF8.GetString(
            Convert.FromBase64String(content.Content.Replace("\n", "")));

        return new SourceContextLines(
            SourceCodeClientHelper.ExtractContext(decoded, lineNumber, contextLines),
            resolvedPath);
    }

    public override async Task<CommitInfo?> GetCommitAsync(ResolvedRepository repo, string commitSha)
    {
        var baseApi = GetBaseApiUrl(repo.BaseUrl);
        var url = $"{baseApi}/repos/{repo.RepositoryOwner}/{repo.RepositoryName}/commits/{commitSha}";

        using var http = CreateHttpClient(repo.AccessToken);
        var response = await http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;

        var commit = await response.Content.ReadFromJsonAsync<GitHubCommit>();
        if (commit == null) return null;

        var commitUrl = $"{repo.BaseUrl.TrimEnd('/')}/{repo.RepositoryOwner}/{repo.RepositoryName}/commit/{commitSha}";
        return new CommitInfo(
            commitSha,
            commit.Commit?.Message,
            commit.Commit?.Author?.Name,
            commit.Commit?.Author?.Email,
            commit.Commit?.Author?.Date,
            commitUrl);
    }

    public async Task<RepositoryChanges?> GetChangesAsync(ResolvedRepository repo, string from, string to)
    {
        using var http = CreateHttpClient(repo.AccessToken);
        var url = $"{GetRepositoryUrl(repo)}/compare/{Uri.EscapeDataString(from)}...{Uri.EscapeDataString(to)}?per_page={PageSize}";
        List<string>? files = null;
        var shas = new HashSet<string>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var comparison = await GetAsync<GitHubComparison>(http, $"{url}&page={page}");
            if (comparison is null) return null;

            // Only the first page has the files
            files ??= comparison.Files?.Select(f => f.Filename).OfType<string>().ToList() ?? [];
            shas.UnionWith(comparison.Commits?.Select(c => c.Sha).OfType<string>() ?? []);
            if (comparison.Commits is not { Count: PageSize }) break;
        }

        return new RepositoryChanges(files ?? [], shas);
    }

    public async Task<List<CommitInfo>> GetCommitsOfFileAsync(ResolvedRepository repo, string to, string path)
    {
        using var http = CreateHttpClient(repo.AccessToken);
        var commits = await GetAsync<List<GitHubCommit>>(http,
            $"{GetRepositoryUrl(repo)}/commits?sha={Uri.EscapeDataString(to)}&path={Uri.EscapeDataString(path)}&per_page={PageSize}");
        return (commits ?? []).Select(c => new CommitInfo(c.Sha ?? "", c.Commit?.Message, c.Commit?.Author?.Name, c.Commit?.Author?.Email, c.Commit?.Author?.Date,
            $"{repo.BaseUrl.TrimEnd('/')}/{repo.RepositoryOwner}/{repo.RepositoryName}/commit/{c.Sha}")).ToList();
    }

    private static string GetRepositoryUrl(ResolvedRepository repo) =>
        $"{GetBaseApiUrl(repo.BaseUrl)}/repos/{repo.RepositoryOwner}/{repo.RepositoryName}";

    private static async Task<string?> ResolvePathAsync(
        HttpClient http, string baseApi, ResolvedRepository repo, string filePath, string? commitSha)
    {
        var candidate = SourceCodeClientHelper.NormalizePath(filePath);

        var directUrl = $"{baseApi}/repos/{repo.RepositoryOwner}/{repo.RepositoryName}/contents/{candidate}";
        if (commitSha != null) directUrl += $"?ref={commitSha}";
        var check = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, directUrl));
        if (check.IsSuccessStatusCode) return candidate;

        var @ref = commitSha ?? repo.DefaultBranch ?? "master";
        var treeUrl = $"{baseApi}/repos/{repo.RepositoryOwner}/{repo.RepositoryName}/git/trees/{@ref}?recursive=1";
        var treeResponse = await http.GetAsync(treeUrl);
        if (!treeResponse.IsSuccessStatusCode) return null;

        var tree = await treeResponse.Content.ReadFromJsonAsync<GitHubTree>();
        var blobs = tree?.Items?.Where(i => i.Type == "blob" && i.Path != null).ToList();
        if (blobs == null || blobs.Count == 0) return null;

        return SourceCodeClientHelper.FindBestMatch(blobs.Select(b => b.Path!), candidate);
    }

    private static string GetBaseApiUrl(string baseUrl) =>
        baseUrl.TrimEnd('/') == "https://github.com"
            ? "https://api.github.com"
            : $"{baseUrl.TrimEnd('/')}/api/v3";

    private HttpClient CreateHttpClient(string token)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
        http.DefaultRequestHeaders.Add("User-Agent", "Sigil/1.0");
        http.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return http;
    }

    private record GitHubFileContent([property: JsonPropertyName("content")] string? Content);

    private record GitHubCommit(
        [property: JsonPropertyName("commit")] GitHubCommitDetail? Commit,
        [property: JsonPropertyName("sha")] string? Sha);

    private record GitHubComparison(
        [property: JsonPropertyName("commits")] List<GitHubCommit>? Commits,
        [property: JsonPropertyName("files")] List<GitHubChangedFile>? Files);

    private record GitHubChangedFile([property: JsonPropertyName("filename")] string? Filename);

    private record GitHubCommitDetail(
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("author")] GitHubCommitAuthor? Author);

    private record GitHubCommitAuthor(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("date")] DateTime? Date);

    private record GitHubTree(
        [property: JsonPropertyName("tree")] List<GitHubTreeItem>? Items);

    private record GitHubTreeItem(
        [property: JsonPropertyName("path")] string? Path,
        [property: JsonPropertyName("type")] string? Type);
}
