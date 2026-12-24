using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Recommendations;

namespace Sigil.Server.Client.Services;

public class ApiRecommendationService(HttpClient http) : IRecommendationService
{
    public async Task<int> GetRecommendationCountAsync(int projectId)
    {
        return await http.GetFromJsonAsync<int>($"api/projects/{projectId}/recommendations/count");
    }

    public async Task<List<ProjectRecommendationResponse>> GetRecommendationsAsync(int projectId)
    {
        return await http.GetFromJsonAsync<List<ProjectRecommendationResponse>>($"api/projects/{projectId}/recommendations") ?? [];
    }

    public async Task RunAnalyzersAsync(int projectId)
    {
        HttpResponseMessage response = await http.PostAsync($"api/projects/{projectId}/recommendations/refresh", new StringContent(""));
        response.EnsureSuccessStatusCode();
    }

    public async Task DismissAsync(int recommendationId)
    {
        HttpResponseMessage response = await http.PutAsJsonAsync($"api/recommendations/{recommendationId}/dismiss", new StringContent(""));
        response.EnsureSuccessStatusCode();
    }
}