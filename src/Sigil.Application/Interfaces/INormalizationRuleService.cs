using Sigil.Application.Models.NormalizationRules;
using Sigil.Domain.Entities;

namespace Sigil.Application.Interfaces;

public interface INormalizationRuleService
{
    Task<List<TextNormalizationRule>> GetRulesAsync(int projectId);
    Task<TextNormalizationRule> CreateRuleAsync(int projectId, CreateNormalizationRuleRequest request);
    Task<TextNormalizationRule?> UpdateRuleAsync(int projectId, int ruleId, UpdateNormalizationRuleRequest request);
    Task<bool> DeleteRuleAsync(int projectId, int ruleId);

    /// <summary>Default rules that were added or corrected after the project got its copy.</summary>
    Task<List<DefaultRuleUpdate>> GetDefaultRuleUpdatesAsync(int projectId);

    /// <summary>Applies the updates the request names and returns all rules of the project.</summary>
    Task<List<TextNormalizationRule>> ApplyDefaultRuleUpdatesAsync(int projectId, ApplyDefaultRulesRequest request);
}
