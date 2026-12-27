using Sigil.Application.Models.Alerts;
using Sigil.Domain.Enums;

namespace Sigil.Server.Client.Services;

/// <summary>Puts alert rules into words.</summary>
public static class AlertRuleText
{
    public static string Trigger(AlertTrigger trigger) => trigger switch
    {
        AlertTrigger.NewIssue => "New issue",
        AlertTrigger.IssueRegression => "Issue comes back",
        AlertTrigger.ThresholdExceeded => "Number of events",
        AlertTrigger.NewHighSeverity => "New high-severity issue",
        AlertTrigger.UsersAffected => "Number of users affected",
        AlertTrigger.EventIncrease => "Increase in events",
        AlertTrigger.MonitorFailure => "Cron job fails",
        _ => trigger.ToString(),
    };

    /// <summary>What the rule waits for and where it sends the alert, in one line.</summary>
    public static string Summary(AlertRuleResponse rule)
    {
        List<string> parts = [Condition(rule)];
        if (rule.Conditions is { Count: > 0 } conditions)
            parts.Add($"only {string.Join(" and ", conditions.GroupBy(c => c.Tag, StringComparer.OrdinalIgnoreCase).Select(g => $"{g.Key} {string.Join(" or ", g.Select(c => c.Value))}"))}");
        if (rule.MinSeverity is { } severity)
            parts.Add($"{severity} or worse");
        parts.Add($"to {rule.AlertChannelName}");
        parts.Add($"at most every {Duration(rule.CooldownPeriod)}");
        return string.Join(", ", parts);
    }

    private static string Condition(AlertRuleResponse rule)
    {
        if (rule is not { ThresholdCount: { } count, ThresholdWindow: { } window })
            return Trigger(rule.Trigger);

        return rule.Trigger switch
        {
            AlertTrigger.UsersAffected => $"{count:N0} users affected in {Duration(window)}",
            AlertTrigger.EventIncrease => $"{rule.ChangePercent:N0}% more events in {Duration(window)} than {Comparison(rule.ComparisonOffset)}, and at least {count:N0}",
            _ => $"{count:N0} events in {Duration(window)}",
        };
    }

    private static string Comparison(TimeSpan? offset) =>
        offset is { } distance ? $"{Duration(distance)} earlier" : "in the period before";

    private static string Duration(TimeSpan time)
    {
        if (time.TotalDays >= 1 && time.TotalDays % 1 == 0) return $"{time.TotalDays:F0}d";
        if (time.TotalHours >= 1 && time.TotalHours % 1 == 0) return $"{time.TotalHours:F0}h";
        return $"{time.TotalMinutes:F0}m";
    }
}
