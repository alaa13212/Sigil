namespace Sigil.Application.Models.NormalizationRules;

public record CreateNormalizationRuleRequest(
    string Pattern,
    string Replacement,
    int Priority,
    bool Enabled,
    string? Description);

public record UpdateNormalizationRuleRequest(
    string Pattern,
    string Replacement,
    int Priority,
    bool Enabled,
    string? Description);

/// <param name="Name">Identifies the default rule.</param>
/// <param name="CurrentPattern">The old pattern the project has, or <c>null</c> when it lacks the rule.</param>
public record DefaultRuleUpdate(string Name, string Pattern, string Replacement, string? CurrentPattern);

/// <param name="Names">The <see cref="DefaultRuleUpdate.Name"/> of every update to apply.</param>
public record ApplyDefaultRulesRequest(List<string> Names);
