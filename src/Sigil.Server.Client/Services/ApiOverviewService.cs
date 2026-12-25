using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Overview;

namespace Sigil.Server.Client.Services;

public class ApiOverviewService(HttpClient http) : IOverviewService
{
    public async Task<IngestionProblems> GetIngestionProblemsAsync(int projectId) =>
        await http.GetFromJsonAsync<IngestionProblems>($"api/projects/{projectId}/ingestion-problems") ?? new IngestionProblems(0, 0, 0);

    public async Task<List<TeamProjectOverview>> GetTeamProjectsAsync(int teamId, int days = 7) =>
        await http.GetFromJsonAsync<List<TeamProjectOverview>>($"api/teams/{teamId}/overview?days={days}") ?? [];
}
