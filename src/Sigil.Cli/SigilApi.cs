using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Sigil.Application.Models;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Projects;
using Sigil.Application.Models.Releases;

namespace Sigil.Cli;

/// <summary>Reads from a Sigil server with an API token.</summary>
internal sealed class SigilApi : IDisposable
{
    private readonly HttpClient _http;

    public SigilApi(HttpMessageHandler handler, Uri url, string token)
    {
        _http = new HttpClient(handler, disposeHandler: false) { BaseAddress = url, Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("sigil-cli", null));

        // The value comes from a person, and one with a line break must not end up in the message of an exception
        if (!_http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {token}") || token.Any(c => c is <= ' ' or > '~'))
            throw new CliException("The API token has characters no token has. Copy it again from Settings → API Tokens.");
    }

    public Uri Url => _http.BaseAddress!;

    public Task<UserInfo> GetUserAsync(CancellationToken ct) =>
        GetAsync("api/account/me", CliJson.Shared.UserInfo, "The account", ct);

    public Task<List<ProjectResponse>> GetProjectsAsync(CancellationToken ct) =>
        GetAsync("api/projects", CliJson.Shared.ListProjectResponse, "The project list", ct);

    public Task<PagedResponse<IssueSummary>> GetIssuesAsync(int projectId, Query query, CancellationToken ct) =>
        GetAsync($"api/projects/{projectId}/issues{query}", CliJson.Shared.PagedResponseIssueSummary, $"Project {projectId}", ct);

    public Task<IssueDetailResponse> GetIssueAsync(int id, CancellationToken ct) =>
        GetAsync($"api/issues/{id}", CliJson.Shared.IssueDetailResponse, $"Issue {id}", ct);

    public Task<PagedResponse<EventSummary>> GetProjectEventsAsync(int projectId, Query query, CancellationToken ct) =>
        GetAsync($"api/projects/{projectId}/events{query}", CliJson.Shared.PagedResponseEventSummary, $"Project {projectId}", ct);

    public Task<PagedResponse<EventSummary>> GetIssueEventsAsync(int issueId, Query query, CancellationToken ct) =>
        GetAsync($"api/issues/{issueId}/events{query}", CliJson.Shared.PagedResponseEventSummary, $"Issue {issueId}", ct);

    public Task<EventDetailResponse> GetEventAsync(long id, CancellationToken ct) =>
        GetAsync($"api/events/{id}", CliJson.Shared.EventDetailResponse, $"Event {id}", ct);

    /// <summary>The event, or <c>null</c> when it is no longer stored.</summary>
    public Task<EventDetailResponse?> FindEventAsync(long id, CancellationToken ct) =>
        FindAsync($"api/events/{id}", CliJson.Shared.EventDetailResponse, ct);

    public Task<List<BreadcrumbResponse>> GetBreadcrumbsAsync(long eventId, CancellationToken ct) =>
        GetAsync($"api/events/{eventId}/breadcrumbs", CliJson.Shared.ListBreadcrumbResponse, $"Event {eventId}", ct);

    public Task<PagedResponse<ReleaseHealthSummary>> GetReleasesAsync(int projectId, Query query, CancellationToken ct) =>
        GetAsync($"api/projects/{projectId}/releases{query}", CliJson.Shared.PagedResponseReleaseHealthSummary, $"Project {projectId}", ct);

    public Task<ReleaseDetailResponse> GetReleaseAsync(int id, CancellationToken ct) =>
        GetAsync($"api/releases/{id}", CliJson.Shared.ReleaseDetailResponse, $"Release {id}", ct);

    public void Dispose() => _http.Dispose();

    private async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> type, string what, CancellationToken ct) where T : class =>
        await FindAsync(path, type, ct)
            // The server does not tell the two apart
            ?? throw new CliException($"{what} does not exist, or you have no access to it.");

    private async Task<T?> FindAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await _http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw await FailureAsync(response, ct);

            await using var body = await response.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync(body, type, ct) ?? throw NotSigil();
        }
        catch (JsonException)
        {
            throw NotSigil();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new CliException($"Cannot reach {Url}: {ex.Message}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new CliException($"{Url} did not answer in time.");
        }
    }

    private async Task<CliException> FailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return new CliException($"{Url} did not accept the API token. It may be revoked or expired: create one in Settings → API Tokens, then run 'sigil login'.");
            case HttpStatusCode.Forbidden:
                return new CliException("The API token does not give access to this.");
            case >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest:
                return new CliException($"{Url} redirects to {response.Headers.Location}. Use the address it redirects to.");
            case HttpStatusCode.BadRequest:
                var error = await ReadErrorAsync(response, ct);
                return new CliException(error ?? "The server refused the request as invalid.");
            default:
                return new CliException($"{Url} answered with an error ({(int)response.StatusCode}).");
        }
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(ct), CliJson.Shared.ApiError)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private CliException NotSigil() => new($"{Url} did not answer like a Sigil server of this version. Check the address.");
}

/// <summary>Query string that leaves out the values that are not set.</summary>
internal sealed class Query
{
    private readonly List<string> _parts = [];

    public Query Add(string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) _parts.Add($"{name}={Uri.EscapeDataString(value)}");
        return this;
    }

    public Query Add(string name, int value) => Add(name, value.ToString());
    public Query Add(string name, bool value) => Add(name, value ? "true" : "false");
    public Query Add(string name, DateTimeOffset? value) => Add(name, value?.UtcDateTime.ToString("O"));

    public override string ToString() => _parts.Count == 0 ? "" : "?" + string.Join('&', _parts);
}
