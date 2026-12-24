using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Digestion;

namespace Sigil.Server.Client.Services;

internal class ApiDigestionMonitorService(HttpClient http) : IDigestionMonitorService
{
    public async Task<DigestionStats> GetStatsAsync() =>
        await http.GetFromJsonAsync<DigestionStats>("api/admin/digestion/stats") ?? new DigestionStats();

    public async Task<List<EnvelopeFailureGroup>> GetFailureGroupsAsync(int limit = 50) =>
        await http.GetFromJsonAsync<List<EnvelopeFailureGroup>>($"api/admin/digestion/failures?limit={limit}") ?? [];

    public Task<int> RetryFailedAsync(IEnumerable<long>? ids = null) => RetryAsync(new { ids = ids?.ToList() });

    public Task<int> RetryFailureGroupAsync(int projectId, string error) => RetryAsync(new { projectId, error });

    private async Task<int> RetryAsync<TRequest>(TRequest request)
    {
        var response = await http.PostAsJsonAsync("api/admin/digestion/retry", request);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<RetryResponse>();
        return result?.RetriedCount ?? 0;
    }

    private record RetryResponse(int RetriedCount);
}
