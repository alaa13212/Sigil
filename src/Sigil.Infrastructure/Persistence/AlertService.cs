using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Alerts;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

internal class AlertService(
    SigilDbContext dbContext,
    IDateTime dateTime,
    IEnumerable<IAlertSender> senders,
    IAppConfigService appConfigService) : IAlertService, IAlertEvaluationService
{
    
    #region CRUD
    
    public async Task<List<AlertRuleResponse>> GetRulesForProjectAsync(int projectId)
    {
        var rules = await dbContext.AlertRules
            .Include(r => r.AlertChannel)
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();

        return rules.Select(ToResponse).ToList();
    }

    public async Task<AlertRuleResponse> CreateRuleAsync(int projectId, CreateAlertRuleRequest request)
    {
        var rule = new AlertRule
        {
            ProjectId = projectId,
            Name = request.Name,
            Trigger = request.Trigger,
            AlertChannelId = request.AlertChannelId,
            ThresholdCount = request.ThresholdCount,
            ThresholdWindow = request.ThresholdWindow,
            MinSeverity = request.MinSeverity,
            ChangePercent = request.ChangePercent,
            ComparisonOffset = request.ComparisonOffset,
            Conditions = Normalize(request.Conditions),
            CooldownPeriod = request.CooldownPeriod ?? TimeSpan.FromMinutes(30),
            Enabled = request.Enabled,
            CreatedAt = dateTime.UtcNow
        };

        dbContext.AlertRules.Add(rule);
        await dbContext.SaveChangesAsync();

        await dbContext.Entry(rule).Reference(r => r.AlertChannel).LoadAsync();
        return ToResponse(rule);
    }

    public async Task<AlertRuleResponse?> UpdateRuleAsync(int projectId, int ruleId, UpdateAlertRuleRequest request)
    {
        var rule = await dbContext.AlertRules.AsTracking()
            .Include(r => r.AlertChannel)
            .FirstOrDefaultAsync(r => r.Id == ruleId && r.ProjectId == projectId);
        if (rule is null) return null;

        rule.Name = request.Name;
        rule.Trigger = request.Trigger;
        rule.AlertChannelId = request.AlertChannelId;
        rule.ThresholdCount = request.ThresholdCount;
        rule.ThresholdWindow = request.ThresholdWindow;
        rule.MinSeverity = request.MinSeverity;
        rule.ChangePercent = request.ChangePercent;
        rule.ComparisonOffset = request.ComparisonOffset;
        rule.Conditions = Normalize(request.Conditions);
        rule.CooldownPeriod = request.CooldownPeriod;
        rule.Enabled = request.Enabled;

        await dbContext.SaveChangesAsync();

        if (rule.AlertChannel?.Id != request.AlertChannelId)
            await dbContext.Entry(rule).Reference(r => r.AlertChannel).LoadAsync();

        return ToResponse(rule);
    }

    public async Task<bool> DeleteRuleAsync(int projectId, int ruleId)
    {
        var deleted = await dbContext.AlertRules.Where(r => r.Id == ruleId && r.ProjectId == projectId).ExecuteDeleteAsync();
        return deleted > 0;
    }

    public async Task<bool> ToggleRuleAsync(int projectId, int ruleId, bool enabled)
    {
        var rule = await dbContext.AlertRules.AsTracking().FirstOrDefaultAsync(r => r.Id == ruleId && r.ProjectId == projectId);
        if (rule is null) return false;

        rule.Enabled = enabled;
        await dbContext.SaveChangesAsync();
        return true;
    }

    public async Task SendTestAlertAsync(int projectId, int ruleId)
    {
        var rule = await dbContext.AlertRules
            .Include(r => r.Project)
            .Include(r => r.AlertChannel)
            .FirstOrDefaultAsync(r => r.Id == ruleId && r.ProjectId == projectId);

        if (rule is null) throw new InvalidOperationException($"Alert rule {ruleId} not found.");

        var sender = GetSender(rule.AlertChannel!.Type);
        var baseUrl = GetBaseUrl();
        if (rule.Trigger == AlertTrigger.MonitorFailure)
        {
            var now = dateTime.UtcNow;
            var fakeMonitor = new CronMonitor { ProjectId = rule.ProjectId, Project = rule.Project, Slug = "test-job", Environment = "production" };
            await sender.SendAsync(rule, fakeMonitor, new CronCheckIn { Status = CheckInStatus.Missed, StartedAt = now, ExpectedAt = now }, $"{baseUrl}/projects/{rule.ProjectId}/monitors");
            return;
        }

        var fakeIssue = new Issue
        {
            Id = 0,
            ProjectId = rule.ProjectId,
            Project = rule.Project,
            Title = "Test Alert Issue",
            ExceptionType = "TestException",
            Fingerprint = "test",
            Level = Severity.Error,
            Status = IssueStatus.Open,
            OccurrenceCount = 42,
            FirstSeen = dateTime.UtcNow.AddDays(-1),
            LastSeen = dateTime.UtcNow
        };

        await sender.SendAsync(rule, fakeIssue, $"{baseUrl}/projects/{rule.ProjectId}/issues/0");
    }

    #endregion

    #region Evaluation

    public async Task EvaluateNewIssueAsync(Issue issue, bool isNew = true, EventIdRange? newEvents = null)
    {
        foreach (var rule in await GetEnabledRulesAsync(issue, AlertTrigger.NewIssue, AlertTrigger.NewHighSeverity))
        {
            if (rule.Trigger == AlertTrigger.NewHighSeverity && !issue.Level.IsAtLeast(Severity.Error)) continue;

            if (HasConditions(rule) ? await IsFirstMatchAsync(rule, issue, newEvents) : isNew)
                await FireAsync(rule, issue);
        }
    }

    public async Task EvaluateRegressionAsync(Issue issue, bool cameBack = true, EventIdRange? newEvents = null)
    {
        foreach (var rule in await GetEnabledRulesAsync(issue, AlertTrigger.IssueRegression))
        {
            // The event that opened the issue may not meet the conditions, while a later one does
            if (HasConditions(rule) ? await IsFirstMatchAsync(rule, issue, newEvents, issue.CameBackAt) : cameBack)
                await FireAsync(rule, issue);
        }
    }

    public async Task EvaluateFrequencyAsync(Issue issue)
    {
        var rules = await GetEnabledRulesAsync(issue, AlertTrigger.ThresholdExceeded, AlertTrigger.UsersAffected, AlertTrigger.EventIncrease);
        foreach (var rule in rules)
        {
            if (rule.ThresholdCount is not { } threshold || rule.ThresholdWindow is not { } window) continue;

            var windowStart = dateTime.UtcNow - window;
            var recent = EventsOf(rule, issue).Where(e => e.Timestamp >= windowStart);
            var reached = rule.Trigger switch
            {
                AlertTrigger.UsersAffected => await recent.Where(e => e.UserId != null).Select(e => e.UserId).Distinct().CountAsync() >= threshold,
                AlertTrigger.EventIncrease => await HasIncreasedAsync(rule, issue, await recent.CountAsync(), threshold, windowStart, window),
                _ => await recent.CountAsync() >= threshold,
            };

            if (reached)
                await FireAsync(rule, issue);
        }
    }

    public async Task EvaluateMonitorAsync(CronMonitor monitor, CronCheckIn failure)
    {
        // Tracked like the monitor may be: an untracked project would be saved with it, over changes made in the meantime
        monitor.Project ??= await dbContext.Projects.AsTracking().FirstAsync(p => p.Id == monitor.ProjectId);
        var url = $"{GetBaseUrl()}/projects/{monitor.ProjectId}/monitors/{monitor.Id}";
        foreach (var rule in await GetEnabledRulesAsync(monitor.ProjectId, AlertTrigger.MonitorFailure))
        {
            if (HasConditions(rule) && !rule.Conditions!.Any(c => c.Value.Equals(monitor.Environment, StringComparison.OrdinalIgnoreCase))) continue;

            await FireAsync(rule, new AlertHistory { AlertRuleId = rule.Id, MonitorId = monitor.Id }, sender => sender.SendAsync(rule, monitor, failure, url));
        }
    }

    /// <summary>Compares the events of the window with those of the same length of time before it.</summary>
    private async Task<bool> HasIncreasedAsync(AlertRule rule, Issue issue, int recent, int minimum, DateTime windowStart, TimeSpan window)
    {
        if (rule.ChangePercent is not { } percent || recent < minimum) return false;

        var offset = rule.ComparisonOffset ?? window;
        var earlierStart = windowStart - offset;
        var earlierEnd = earlierStart + window;

        // Nothing can be said about a time before the issue existed, or whose events are deleted by now
        if (issue.FirstSeen > earlierStart) return false;
        if (!await dbContext.Events.AnyAsync(e => e.ProjectId == issue.ProjectId && e.Timestamp <= earlierStart)) return false;

        var earlier = await EventsOf(rule, issue).CountAsync(e => e.Timestamp >= earlierStart && e.Timestamp < earlierEnd);
        return recent > earlier && (recent - earlier) * 100L >= (long)earlier * percent;
    }

    private static bool HasConditions(AlertRule rule) => rule.Conditions is { Count: > 0 };

    /// <summary>Events of the issue that meet the conditions of the rule. Upper and lower case do not matter.</summary>
    private IQueryable<CapturedEvent> EventsOf(AlertRule rule, Issue issue)
    {
        var events = dbContext.Events.Where(e => e.IssueId == issue.Id);
        foreach (var condition in (rule.Conditions ?? []).GroupBy(c => c.Tag.ToLowerInvariant(), c => c.Value.ToLowerInvariant()))
        {
            var tag = condition.Key;
            var values = condition.ToList();
            events = events.Where(e => e.Tags.Any(t => t.TagKey!.Key.ToLower() == tag && values.Contains(t.Value.ToLower())));
        }
        return events;
    }

    private async Task<bool> MatchesAsync(AlertRule rule, Issue issue, EventIdRange? newEvents) =>
        newEvents is not null && await EventsOf(rule, issue).AnyAsync(e => e.Id >= newEvents.First && e.Id <= newEvents.Last);

    /// <summary>Whether the new events are the first to meet the conditions, of all events or of those received since a time.</summary>
    private async Task<bool> IsFirstMatchAsync(AlertRule rule, Issue issue, EventIdRange? newEvents, DateTime? since = null) =>
        await MatchesAsync(rule, issue, newEvents) &&
        !await EventsOf(rule, issue).AnyAsync(e => e.Id < newEvents!.First && (since == null || e.ReceivedAt >= since));

    #endregion

    #region History

    public async Task<PagedResponse<AlertHistoryResponse>> GetAlertHistoryAsync(int projectId, int page = 1, int pageSize = 50)
    {
        var query = dbContext.AlertHistory
            .Where(h => h.AlertRule!.ProjectId == projectId)
            .Include(h => h.AlertRule)
            .Include(h => h.Issue)
            .Include(h => h.Monitor)
            .OrderByDescending(h => h.FiredAt);

        var total = await query.CountAsync();
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var responses = items.Select(h => new AlertHistoryResponse(
            h.Id,
            h.AlertRuleId,
            h.AlertRule?.Name ?? "",
            h.IssueId,
            IssueTitle.Display(h.Issue?.Title, h.Issue?.SuggestedEventMessage),
            h.FiredAt,
            h.Status,
            h.ErrorMessage,
            h.MonitorId,
            h.Monitor?.Slug)).ToList();

        return new PagedResponse<AlertHistoryResponse>(responses, total, page, pageSize);
    }

    #endregion

    #region Helpers

    private string GetBaseUrl() =>
        appConfigService.HostUrl?.TrimEnd('/') ?? "";

    /// <summary>Rules with one of the triggers that the severity of the issue is high enough for.</summary>
    private async Task<List<AlertRule>> GetEnabledRulesAsync(Issue issue, params AlertTrigger[] triggers)
    {
        var rules = await GetEnabledRulesAsync(issue.ProjectId, triggers);
        return rules.Where(r => r.MinSeverity is not { } minimum || issue.Level.IsAtLeast(minimum)).ToList();
    }

    private Task<List<AlertRule>> GetEnabledRulesAsync(int projectId, params AlertTrigger[] triggers) =>
        dbContext.AlertRules.AsNoTracking()
            .Include(r => r.AlertChannel)
            .Where(r => r.ProjectId == projectId && r.Enabled && triggers.Contains(r.Trigger))
            .OrderBy(r => r.Id)
            .ToListAsync();

    private Task FireAsync(AlertRule rule, Issue issue)
    {
        var issueUrl = issue.Id > 0 ? $"{GetBaseUrl()}/projects/{issue.ProjectId}/issues/{issue.Id}" : "";
        return FireAsync(rule, new AlertHistory { AlertRuleId = rule.Id, IssueId = issue.Id > 0 ? issue.Id : null }, sender => sender.SendAsync(rule, issue, issueUrl));
    }

    /// <summary>Sends an alert, unless the rule sent one about the same subject lately.</summary>
    /// <param name="entry">Names the rule and the subject. It is stored with the result.</param>
    private async Task FireAsync(AlertRule rule, AlertHistory entry, Func<IAlertSender, Task<bool>> send)
    {
        // Cooldown check. Alerts that were held back must not prolong it, or a steady issue would stay silent for good
        var cutoff = dateTime.UtcNow - rule.CooldownPeriod;
        var recentFire = await dbContext.AlertHistory
            .AnyAsync(h => h.AlertRuleId == rule.Id && h.IssueId == entry.IssueId && h.MonitorId == entry.MonitorId && h.FiredAt >= cutoff
                           && h.Status != AlertDeliveryStatus.Throttled);

        if (recentFire)
        {
            await RecordAsync(entry, AlertDeliveryStatus.Throttled, null);
            return;
        }

        var sender = GetSender(rule.AlertChannel!.Type);

        try
        {
            var success = await send(sender);
            await RecordAsync(entry, success ? AlertDeliveryStatus.Sent : AlertDeliveryStatus.Failed,
                success ? null : "Sender returned failure.");
        }
        catch (Exception ex)
        {
            await RecordAsync(entry, AlertDeliveryStatus.Failed, ex.Message);
        }
    }

    private async Task RecordAsync(AlertHistory entry, AlertDeliveryStatus status, string? error)
    {
        entry.FiredAt = dateTime.UtcNow;
        entry.Status = status;
        entry.ErrorMessage = error;
        dbContext.AlertHistory.Add(entry);
        await dbContext.SaveChangesAsync();
    }

    private IAlertSender GetSender(AlertChannelType channel) =>
        senders.FirstOrDefault(s => s.Channel == channel)
        ?? throw new InvalidOperationException($"No sender registered for channel {channel}.");

    private static AlertRuleResponse ToResponse(AlertRule r) => new(
        r.Id, r.ProjectId, r.Name, r.Trigger,
        r.AlertChannelId, r.AlertChannel?.Name ?? "",
        r.ThresholdCount, r.ThresholdWindow, r.MinSeverity,
        r.CooldownPeriod, r.Enabled, r.CreatedAt,
        r.ChangePercent, r.ComparisonOffset, r.Conditions);

    private static List<AlertCondition>? Normalize(List<AlertCondition>? conditions) => conditions is { Count: > 0 }
        ? conditions.Select(c => new AlertCondition(c.Tag.Trim(), c.Value.Trim())).Distinct().ToList()
        : null;

    #endregion
}
