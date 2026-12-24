using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Sigil.Application.Models;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Projects;
using Sigil.Application.Models.Releases;

namespace Sigil.Cli;

/// <summary>Reads from a Sigil server with an API token, or signs in to get one.</summary>
internal sealed class SigilApi : IDisposable
{
    private readonly HttpClient _http;

    public SigilApi(HttpMessageHandler handler, Uri url, string? token)
    {
        _http = new HttpClient(handler, disposeHandler: false) { BaseAddress = url, Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("sigil-cli", null));

        if (token is null) return;

        // The value comes from a person, and one with a line break must not end up in the message of an exception
        if (!_http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {token}") || token.Any(c => c is <= ' ' or > '~'))
            throw new CliException("The API token has characters no token has. Copy it again from Settings → API Tokens.");
    }

    public Uri Url => _http.BaseAddress!;

    /// <returns>The codes of a new login, or <c>null</c> when the server is too old to sign in through the browser.</returns>
    public Task<StartCliLoginResponse?> StartLoginAsync(string clientName, CancellationToken ct) =>
        PostAsync("api/cli-login", new StartCliLoginRequest(clientName), CliJson.Shared.StartCliLoginRequest, CliJson.Shared.StartCliLoginResponse, ct);

    public async Task<CompleteCliLoginResponse> CompleteLoginAsync(string deviceCode, CancellationToken ct) =>
        await PostAsync("api/cli-login/token", new CompleteCliLoginRequest(deviceCode), CliJson.Shared.CompleteCliLoginRequest, CliJson.Shared.CompleteCliLoginResponse, ct)
            ?? throw NotSigil();

    /// <returns>Whether the server revoked the token.</returns>
    public Task<bool> RevokeAsync(string token, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, "api/cli-login/revoke")
        {
            Content = JsonContent.Create(new RevokeCliTokenRequest(token), CliJson.Shared.RevokeCliTokenRequest),
        }, response => Task.FromResult(response.IsSuccessStatusCode), ct);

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

    private Task<T?> FindAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken ct) where T : class =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, path), response => ReadAsync(response, type, ct), ct);

    private Task<T?> PostAsync<TBody, T>(string path, TBody body, JsonTypeInfo<TBody> bodyType, JsonTypeInfo<T> type, CancellationToken ct) where T : class =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, bodyType) }, response => ReadAsync(response, type, ct), ct);

    private async Task<T?> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken ct) where T : class
    {
        if (IsMissing(response)) return null;

        await using var body = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync(body, type, ct) ?? throw NotSigil();
    }

    /// <summary>Sends a request and reads its answer, which is a success or not found. Everything else is explained.</summary>
    private async Task<T> SendAsync<T>(HttpRequestMessage request, Func<HttpResponseMessage, Task<T>> read, CancellationToken ct)
    {
        try
        {
            using var _ = request;
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode && !IsMissing(response)) throw await FailureAsync(response, ct);

            return await read(response);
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

    /// <summary>A server without the endpoint of a POST refuses the method, since its pages take every address for a GET.</summary>
    private static bool IsMissing(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed;

    private async Task<CliException> FailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return new CliException($"{Url} did not accept the API token. It may be revoked or expired. Run 'sigil login' to sign in again, or replace the token in SIGIL_TOKEN if you set it.");
            case HttpStatusCode.Forbidden:
                return new CliException("The API token does not give access to this.");
            case >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest:
                return new CliException($"{Url} redirects to {response.Headers.Location}. Use the address it redirects to.");
            case HttpStatusCode.TooManyRequests:
                return new CliException($"{Url} is busy. Try again in a few minutes.");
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
