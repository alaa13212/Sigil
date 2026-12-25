using System.Net.Http.Json;
using System.Text.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Scrubbing;

namespace Sigil.Server.Client.Services;

public class ApiProjectScrubbingService(HttpClient http) : IProjectScrubbingService
{
    public async Task<ScrubbingSettings> GetAsync(int projectId) =>
        await http.GetFromJsonAsync<ScrubbingSettings>($"api/projects/{projectId}/scrubbing") ?? ScrubbingSettings.Default;

    public async Task<ScrubbingSettings> SetAsync(int projectId, ScrubbingSettings settings)
    {
        var response = await http.PutAsJsonAsync($"api/projects/{projectId}/scrubbing", settings);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            throw new InvalidOperationException(body.TryGetProperty("error", out var error) ? error.GetString() : "The settings were not saved.");
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ScrubbingSettings>() ?? settings;
    }
}
