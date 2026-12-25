using System.Net;
using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;

namespace Sigil.Infrastructure.Integrations;

internal abstract class SourceCodeClientBase(IHttpClientFactory httpClientFactory)
{
    protected HttpClient CreateClient() => httpClientFactory.CreateClient();

    public async Task<SourceContextLines?> GetSourceContextAsync(
        ResolvedRepository repo, string filePath, int lineNumber, string? commitSha, int contextLines = 5)
    {
        var result = await GetSourceContextCoreAsync(repo, filePath, lineNumber, commitSha, contextLines);

        // If search failed with a specific commit SHA, retry with default branch
        if (result == null && commitSha != null)
            result = await GetSourceContextCoreAsync(repo, filePath, lineNumber, null, contextLines);

        return result;
    }

    protected abstract Task<SourceContextLines?> GetSourceContextCoreAsync(
        ResolvedRepository repo, string filePath, int lineNumber, string? commitSha, int contextLines);

    public abstract Task<CommitInfo?> GetCommitAsync(ResolvedRepository repo, string commitSha);

    /// <summary>Most commits that are read of a file or per page of a comparison.</summary>
    protected const int PageSize = 100;

    /// <summary>A release with more commits than this has too many to suspect one of them.</summary>
    protected const int MaxPages = 5;

    protected static string EscapePath(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <returns><c>null</c> if the host has no such thing.</returns>
    protected static async Task<T?> GetAsync<T>(HttpClient http, string url) where T : class
    {
        using var response = await http.GetAsync(url);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity) return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>();
    }
}
