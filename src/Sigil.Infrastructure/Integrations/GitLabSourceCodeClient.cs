using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Web;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Integrations;

internal class GitLabSourceCodeClient(IHttpClientFactory httpClientFactory)
    : SourceCodeClientBase(httpClientFactory), ISourceCodeClient
{
    public ProviderType ProviderType => ProviderType.GitLab;

    protected override async Task<SourceContextLines?> GetSourceContextCoreAsync(
        ResolvedRepository repo, string filePath, int lineNumber, string? commitSha, int contextLines)
    {
        var baseApi = $"{repo.BaseUrl.TrimEnd('/')}/api/v4";
        var projectPath = HttpUtility.UrlEncode($"{repo.RepositoryOwner}/{repo.RepositoryName}");
        var @ref = commitSha ?? repo.DefaultBranch ?? "master";

        using var http = CreateHttpClient(repo.AccessToken);

        var resolvedPath = await ResolvePathAsync(http, baseApi, projectPath, filePath, @ref);
        if (resolvedPath == null) return null;

        var encodedFilePath = HttpUtility.UrlEncode(resolvedPath);
        var url = $"{baseApi}/projects/{projectPath}/repository/files/{encodedFilePath}/raw?ref={@ref}";

        var response = await http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;

        var content = await response.Content.ReadAsStringAsync();
        return new SourceContextLines(
            SourceCodeClientHelper.ExtractContext(content, lineNumber, contextLines),
            resolvedPath);
    }

    public override async Task<CommitInfo?> GetCommitAsync(ResolvedRepository repo, string commitSha)
    {
        var baseApi = $"{repo.BaseUrl.TrimEnd('/')}/api/v4";
        var projectPath = HttpUtility.UrlEncode($"{repo.RepositoryOwner}/{repo.RepositoryName}");
        var url = $"{baseApi}/projects/{projectPath}/repository/commits/{commitSha}";

        using var http = CreateHttpClient(repo.AccessToken);
        var response = await http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;

        var commit = await response.Content.ReadFromJsonAsync<GitLabCommit>();
        if (commit == null) return null;

        var commitUrl = $"{repo.BaseUrl.TrimEnd('/')}/{repo.RepositoryOwner}/{repo.RepositoryName}/-/commit/{commitSha}";
        return new CommitInfo(
            commitSha,
            commit.Title,
            commit.AuthorName,
            commit.AuthorEmail,
            commit.CommittedDate,
            commitUrl);
    }

    public async Task<RepositoryChanges?> GetChangesAsync(ResolvedRepository repo, string from, string to)
    {
        using var http = CreateHttpClient(repo.AccessToken);
        var comparison = await GetAsync<GitLabComparison>(http,
            $"{GetRepositoryUrl(repo)}/compare?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");
        return comparison is null ? null : new RepositoryChanges(
            comparison.Diffs?.Select(d => d.NewPath).OfType<string>().ToList() ?? [],
            comparison.Commits?.Select(c => c.Id).OfType<string>().ToHashSet() ?? []);
    }

    public async Task<List<CommitInfo>> GetCommitsOfFileAsync(ResolvedRepository repo, string to, string path)
    {
        using var http = CreateHttpClient(repo.AccessToken);
        var commits = await GetAsync<List<GitLabCommit>>(http,
            $"{GetRepositoryUrl(repo)}/commits?ref_name={Uri.EscapeDataString(to)}&path={Uri.EscapeDataString(path)}&per_page={PageSize}");
        return (commits ?? []).Select(c => new CommitInfo(c.Id ?? "", c.Title, c.AuthorName, c.AuthorEmail, c.CommittedDate,
            $"{repo.BaseUrl.TrimEnd('/')}/{repo.RepositoryOwner}/{repo.RepositoryName}/-/commit/{c.Id}")).ToList();
    }

    private static string GetRepositoryUrl(ResolvedRepository repo) =>
        $"{repo.BaseUrl.TrimEnd('/')}/api/v4/projects/{Uri.EscapeDataString($"{repo.RepositoryOwner}/{repo.RepositoryName}")}/repository";

    private static async Task<string?> ResolvePathAsync(
        HttpClient http, string baseApi, string projectPath, string filePath, string @ref)
    {
        var candidate = SourceCodeClientHelper.NormalizePath(filePath);

        var encodedCandidate = HttpUtility.UrlEncode(candidate);
        var directUrl = $"{baseApi}/projects/{projectPath}/repository/files/{encodedCandidate}?ref={@ref}";
        var check = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, directUrl));
        if (check.IsSuccessStatusCode) return candidate;

        var allPaths = new List<string>();
        var treeUrl = (string?)$"{baseApi}/projects/{projectPath}/repository/tree?recursive=true&ref={@ref}&per_page=100";

        while (treeUrl != null)
        {
            var treeResponse = await http.GetAsync(treeUrl);
            if (!treeResponse.IsSuccessStatusCode) break;

            var items = await treeResponse.Content.ReadFromJsonAsync<List<GitLabTreeItem>>();
            if (items != null)
                allPaths.AddRange(items.Where(i => i.Type == "blob" && i.Path != null).Select(i => i.Path!));

            treeUrl = ParseNextLink(treeResponse);
        }

        return allPaths.Count == 0 ? null : SourceCodeClientHelper.FindBestMatch(allPaths, candidate);
    }

    private static string? ParseNextLink(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out var values)) return null;
        foreach (var value in values)
        {
            foreach (var part in value.Split(','))
            {
                var segments = part.Trim().Split(';');
                if (segments.Length == 2 && segments[1].Trim() == "rel=\"next\"")
                    return segments[0].Trim().Trim('<', '>');
            }
        }
        return null;
    }

    private HttpClient CreateHttpClient(string token)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add("PRIVATE-TOKEN", token);
        return http;
    }

    private record GitLabCommit(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("author_name")] string? AuthorName,
        [property: JsonPropertyName("author_email")] string? AuthorEmail,
        [property: JsonPropertyName("committed_date")] DateTime? CommittedDate,
        [property: JsonPropertyName("id")] string? Id);

    private record GitLabComparison(
        [property: JsonPropertyName("commits")] List<GitLabCommit>? Commits,
        [property: JsonPropertyName("diffs")] List<GitLabDiff>? Diffs);

    private record GitLabDiff([property: JsonPropertyName("new_path")] string? NewPath);

    private record GitLabTreeItem(
        [property: JsonPropertyName("path")] string? Path,
        [property: JsonPropertyName("type")] string? Type);
}
