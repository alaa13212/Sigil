using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence.Analyzers;

internal class OutdatedNormalizationRulesAnalyzer(INormalizationRuleService rules) : IProjectAnalyzer
{
    public const string Id = "outdated-normalization-rules";

    public string AnalyzerId => Id;
    public bool IsRepeatable => false;

    public async Task<ProjectRecommendation?> AnalyzeAsync(Project project, PlatformInfo info)
    {
        var updates = await rules.GetDefaultRuleUpdatesAsync(project.Id);
        if (updates.Count == 0) return null;

        return new ProjectRecommendation
        {
            ProjectId = project.Id,
            AnalyzerId = AnalyzerId,
            Severity = RecommendationSeverity.Warning,
            Title = "Default grouping rules are missing or out of date",
            Description = $"One error can show up as several issues. Rules to add or update: {string.Join(", ", updates.Select(u => u.Name))}.",
            ActionUrl = $"/projects/{project.Id}/settings/normalization"
        };
    }
}
