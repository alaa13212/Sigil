using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Symbolicator is not there or did not answer in time.</summary>
internal sealed class SymbolicatorUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Calls Symbolicator. While it does not answer, events are let through at once, so that they do not pile up.</summary>
internal class SymbolicatorClient(
    IHttpClientFactory http, IServiceScopeFactory scopes, SymbolicatorAccess access, IOptions<SymbolicatorOptions> options, IDateTime dateTime, ILogger<SymbolicatorClient> logger)
{
    public const string HttpClientName = "Symbolicator";

    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);

    /// <summary>How long one request waits. Symbolicator goes on working after it, and is asked again.</summary>
    private const int SecondsPerRequest = 10;

    private DateTime _pausedUntil;

    public bool IsEnabled => options.Value.IsEnabled;

    public async Task<JsonObject> SymbolicateAsync(int projectId, string endpoint, JsonObject request, CancellationToken ct)
    {
        request["sources"] = await SourcesAsync(projectId, ct);
        return await RunAsync(projectId, endpoint, () => JsonContent.Create(request), ct);
    }

    /// <summary>Reads the memory of a crashed process.</summary>
    public async Task<JsonObject> ReadMinidumpAsync(int projectId, byte[] minidump, CancellationToken ct)
    {
        string sources = (await SourcesAsync(projectId, ct)).ToJsonString();
        return await RunAsync(projectId, "minidump", () => new MultipartFormDataContent
        {
            { new StringContent("\"native\""), "platform" },
            { new StringContent(sources), "sources" },
            { new ByteArrayContent(minidump), "upload_file_minidump", "minidump.dmp" },
        }, ct);
    }

    private async Task<JsonArray> SourcesAsync(int projectId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        long newest = await scope.ServiceProvider.GetRequiredService<SigilDbContext>().DebugFiles
            .Where(f => f.ProjectId == projectId).MaxAsync(f => (long?)f.Id, ct) ?? 0;

        var sources = new JsonArray(new JsonObject
        {
            ["id"] = $"sigil-{projectId}",
            ["type"] = "sentry",
            // Symbolicator remembers for an hour which files there are. Another address makes it look again.
            ["url"] = $"{options.Value.SigilUrl.TrimEnd('/')}/api/symbolicator/{projectId}/files?newest={newest}",
            ["token"] = access.TokenFor(projectId),
        });
        if (options.Value.UseMicrosoftSymbols)
        {
            sources.Add(new JsonObject
            {
                ["id"] = "microsoft",
                ["type"] = "http",
                ["url"] = "https://msdl.microsoft.com/download/symbols/",
                ["layout"] = new JsonObject { ["type"] = "symstore" },
                ["filters"] = new JsonObject { ["filetypes"] = new JsonArray("pe", "pdb") },
                ["is_public"] = true,
            });
        }

        return sources;
    }

    private async Task<JsonObject> RunAsync(int projectId, string endpoint, Func<HttpContent> createContent, CancellationToken ct)
    {
        if (dateTime.UtcNow < _pausedUntil) throw new SymbolicatorUnavailableException("Symbolicator did not answer a moment ago.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
        try
        {
            var client = http.CreateClient(HttpClientName);
            var root = new Uri(options.Value.Url!.TrimEnd('/') + "/");
            using var content = createContent();
            var answer = await ReadAsync(await client.PostAsync(new Uri(root, $"{endpoint}?scope=project-{projectId}&timeout={SecondsPerRequest}"), content, timeout.Token), timeout.Token);
            while (answer["status"]?.GetValue<string>() == "pending")
                answer = await ReadAsync(await client.GetAsync(new Uri(root, $"requests/{answer["request_id"]}?timeout={SecondsPerRequest}"), timeout.Token), timeout.Token);
            return answer;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException { StatusCode: null or >= System.Net.HttpStatusCode.InternalServerError } or OperationCanceledException)
        {
            _pausedUntil = dateTime.UtcNow + Pause;
            logger.LogWarning(ex, "Symbolicator at {Url} does not answer. Events are stored without it for {Seconds} seconds.", options.Value.Url, Pause.TotalSeconds);
            throw new SymbolicatorUnavailableException("Symbolicator did not answer.", ex);
        }
    }

    private static async Task<JsonObject> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Symbolicator answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}", null, response.StatusCode);

            return await JsonSerializer.DeserializeAsync<JsonObject>(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct)
                ?? throw new HttpRequestException("Symbolicator sent an empty answer.");
        }
    }
}
