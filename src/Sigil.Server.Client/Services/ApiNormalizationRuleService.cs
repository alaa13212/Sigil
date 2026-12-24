using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.NormalizationRules;
using Sigil.Domain.Entities;

namespace Sigil.Server.Client.Services;

public class ApiNormalizationRuleService(HttpClient http) : INormalizationRuleService
{
    public async Task<List<TextNormalizationRule>> GetRulesAsync(int projectId) =>
        await http.GetFromJsonAsync<List<TextNormalizationRule>>($"api/projects/{projectId}/normalization-rules") ?? [];

    public async Task<TextNormalizationRule> CreateRuleAsync(int projectId, CreateNormalizationRuleRequest request)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/normalization-rules", request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TextNormalizationRule>())!;
    }

    public async Task<TextNormalizationRule?> UpdateRuleAsync(int projectId, int ruleId, UpdateNormalizationRuleRequest request)
    {
        var response = await http.PutAsJsonAsync($"api/projects/{projectId}/normalization-rules/{ruleId}", request);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<TextNormalizationRule>();
    }

    public async Task<bool> DeleteRuleAsync(int projectId, int ruleId)
    {
        var response = await http.DeleteAsync($"api/projects/{projectId}/normalization-rules/{ruleId}");
        return response.IsSuccessStatusCode;
    }

    public async Task<List<DefaultRuleUpdate>> GetDefaultRuleUpdatesAsync(int projectId) =>
        await http.GetFromJsonAsync<List<DefaultRuleUpdate>>($"api/projects/{projectId}/normalization-rules/default-updates") ?? [];

    public async Task<List<TextNormalizationRule>> ApplyDefaultRuleUpdatesAsync(int projectId, ApplyDefaultRulesRequest request)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/normalization-rules/default-updates", request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<TextNormalizationRule>>() ?? [];
    }
}
