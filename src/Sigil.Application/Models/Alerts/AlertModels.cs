using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.Alerts;

public record AlertRuleResponse(
    int Id,
    int ProjectId,
    string Name,
    AlertTrigger Trigger,
    int AlertChannelId,
    string AlertChannelName,
    int? ThresholdCount,
    TimeSpan? ThresholdWindow,
    Severity? MinSeverity,
    TimeSpan CooldownPeriod,
    bool Enabled,
    DateTime CreatedAt,
    int? ChangePercent = null,
    TimeSpan? ComparisonOffset = null,
    List<AlertCondition>? Conditions = null);

/// <param name="ThresholdCount">Number of events or users the trigger waits for. For an increase, the events needed at least.</param>
/// <param name="ChangePercent">How many percent more events than in the earlier period are an increase.</param>
/// <param name="ComparisonOffset">How long before the window the earlier period lies, or <c>null</c> for the period right before it.</param>
/// <param name="Conditions">Tags the events must have. Several values of one tag are alternatives.</param>
public record CreateAlertRuleRequest(
    string Name,
    AlertTrigger Trigger,
    int AlertChannelId,
    int? ThresholdCount = null,
    TimeSpan? ThresholdWindow = null,
    Severity? MinSeverity = null,
    TimeSpan? CooldownPeriod = null,
    bool Enabled = true,
    int? ChangePercent = null,
    TimeSpan? ComparisonOffset = null,
    List<AlertCondition>? Conditions = null);

public record UpdateAlertRuleRequest(
    string Name,
    AlertTrigger Trigger,
    int AlertChannelId,
    int? ThresholdCount,
    TimeSpan? ThresholdWindow,
    Severity? MinSeverity,
    TimeSpan CooldownPeriod,
    bool Enabled,
    int? ChangePercent = null,
    TimeSpan? ComparisonOffset = null,
    List<AlertCondition>? Conditions = null);

public record AlertChannelResponse(
    int Id,
    string Name,
    AlertChannelType Type,
    string Config,
    DateTime CreatedAt);

public record CreateAlertChannelRequest(
    string Name,
    AlertChannelType Type,
    string Config);

public record UpdateAlertChannelRequest(
    string Name,
    AlertChannelType Type,
    string Config);

public record AlertHistoryResponse(
    long Id,
    int AlertRuleId,
    string AlertRuleName,
    int? IssueId,
    string? IssueTitle,
    DateTime FiredAt,
    AlertDeliveryStatus Status,
    string? ErrorMessage,
    int? MonitorId = null,
    string? MonitorName = null);
