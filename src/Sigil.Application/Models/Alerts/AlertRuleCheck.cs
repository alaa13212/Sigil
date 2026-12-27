using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Alerts;

/// <summary>Finds alert rules that could never fire, or not as intended.</summary>
public static class AlertRuleCheck
{
    public const int MaxConditions = 10;
    public const int MaxConditionLength = 200;

    /// <summary>What has to be corrected, or <c>null</c> when the rule can be saved.</summary>
    public static string? Problem(UpdateAlertRuleRequest rule) => Problem(new CreateAlertRuleRequest(
        rule.Name, rule.Trigger, rule.AlertChannelId, rule.ThresholdCount, rule.ThresholdWindow, rule.MinSeverity,
        rule.CooldownPeriod, rule.Enabled, rule.ChangePercent, rule.ComparisonOffset, rule.Conditions));

    /// <inheritdoc cref="Problem(UpdateAlertRuleRequest)"/>
    public static string? Problem(CreateAlertRuleRequest rule)
    {
        if (rule.Trigger is AlertTrigger.ThresholdExceeded or AlertTrigger.UsersAffected or AlertTrigger.EventIncrease)
        {
            if (rule.ThresholdCount is not > 0)
                return rule.Trigger == AlertTrigger.UsersAffected ? "Enter a number of users above zero." : "Enter a number of events above zero.";
            if (rule.ThresholdWindow is not { } window || window <= TimeSpan.Zero)
                return "Enter a time window above zero.";

            if (rule.Trigger == AlertTrigger.EventIncrease)
            {
                if (rule.ChangePercent is not > 0)
                    return "Enter a percentage above zero.";
                if (rule.ComparisonOffset < window)
                    return "The time window must not be longer than the distance to the period it is compared with.";
            }
        }

        var conditions = rule.Conditions ?? [];
        if (conditions.Count > MaxConditions)
            return $"A rule can have at most {MaxConditions} conditions.";
        if (conditions.Any(c => string.IsNullOrWhiteSpace(c.Tag) || string.IsNullOrWhiteSpace(c.Value)))
            return "Enter a tag and a value for every condition.";
        if (rule.Trigger == AlertTrigger.MonitorFailure && conditions.Any(c => !c.Tag.Trim().Equals("environment", StringComparison.OrdinalIgnoreCase)))
            return "Scheduled jobs only have an environment, so a condition cannot use another tag.";
        if (conditions.Any(c => c.Tag.Length > MaxConditionLength || c.Value.Length > MaxConditionLength))
            return $"The tag and value of a condition can have at most {MaxConditionLength} characters.";
        return null;
    }
}
