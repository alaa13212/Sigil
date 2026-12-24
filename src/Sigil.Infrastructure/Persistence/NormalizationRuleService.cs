using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.NormalizationRules;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence.Analyzers;

namespace Sigil.Infrastructure.Persistence;

internal class NormalizationRuleService(
    SigilDbContext dbContext,
    INormalizationRuleCache cache,
    IDateTime dateTime) : INormalizationRuleService, INormalizationRuleEngine
{
    public List<TextNormalizationRule> CreateDefaultRulesPreset() => DefaultNormalizationRules.Create(dateTime.UtcNow);

    public async Task<List<DefaultRuleUpdate>> GetDefaultRuleUpdatesAsync(int projectId) =>
        DefaultNormalizationRules.FindUpdates(await GetRulesAsync(projectId));

    public async Task<List<TextNormalizationRule>> ApplyDefaultRuleUpdatesAsync(int projectId, ApplyDefaultRulesRequest request)
    {
        var rules = await dbContext.TextNormalizationRules.AsTracking().Where(r => r.ProjectId == projectId).ToListAsync();
        var existing = rules.ToHashSet();

        DefaultNormalizationRules.Apply(rules, request.Names, projectId, dateTime.UtcNow);

        dbContext.TextNormalizationRules.AddRange(rules.Where(r => !existing.Contains(r)));
        await dbContext.SaveChangesAsync();
        cache.Invalidate(projectId);

        // The recommendation led here, and would otherwise stay until the next analysis
        if ((await GetDefaultRuleUpdatesAsync(projectId)).Count == 0)
            await dbContext.ProjectRecommendations
                .Where(r => r.ProjectId == projectId && r.AnalyzerId == OutdatedNormalizationRulesAnalyzer.Id)
                .ExecuteDeleteAsync();

        return rules.OrderByDescending(r => r.Priority).ToList();
    }

    public async Task<List<TextNormalizationRule>> GetRulesAsync(int projectId)
    {
        var rules = await dbContext.TextNormalizationRules
            .Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.Priority)
            .ToListAsync();
        return rules.ToList();
    }

    public async Task<TextNormalizationRule> CreateRuleAsync(int projectId, CreateNormalizationRuleRequest request)
    {
        var rule = new TextNormalizationRule
        {
            ProjectId = projectId,
            Pattern = request.Pattern,
            Replacement = request.Replacement,
            Priority = request.Priority,
            Enabled = request.Enabled,
            Description = request.Description,
            CreatedAt = dateTime.UtcNow,
        };

        dbContext.TextNormalizationRules.Add(rule);
        await dbContext.SaveChangesAsync();
        cache.Invalidate(projectId);
        return rule;
    }

    public async Task<TextNormalizationRule?> UpdateRuleAsync(int projectId, int ruleId, UpdateNormalizationRuleRequest request)
    {
        var rule = await dbContext.TextNormalizationRules.AsTracking().FirstOrDefaultAsync(r => r.Id == ruleId && r.ProjectId == projectId);
        if (rule is null) return null;

        rule.Pattern = request.Pattern;
        rule.Replacement = request.Replacement;
        rule.Priority = request.Priority;
        rule.Enabled = request.Enabled;
        rule.Description = request.Description;

        await dbContext.SaveChangesAsync();
        cache.Invalidate(rule.ProjectId);
        return rule;
    }

    public async Task<bool> DeleteRuleAsync(int projectId, int ruleId)
    {
        var rule = await dbContext.TextNormalizationRules.FirstOrDefaultAsync(r => r.Id == ruleId && r.ProjectId == projectId);
        if (rule is null) return false;

        await dbContext.TextNormalizationRules.Where(r => r.Id == ruleId && r.ProjectId == projectId).ExecuteDeleteAsync();
        cache.Invalidate(rule.ProjectId);
        return true;
    }

    public async Task<List<TextNormalizationRule>> GetRawRulesAsync(int projectId)
    {
        if (cache.TryGet(projectId, out var cached) && cached is not null)
            return cached;

        var rules = await dbContext.TextNormalizationRules
            .Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.Priority)
            .ToListAsync();

        cache.Set(projectId, rules);
        return rules;
    }
    
}
