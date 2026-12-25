using Sigil.Application.Models;
using Sigil.Domain.Entities;

namespace Sigil.Application.Interfaces;

/// <summary>Server-side only. Called from the digestion pipeline to evaluate alert rules.</summary>
public interface IAlertEvaluationService
{
    /// <summary>
    /// Fires the rules for new issues. A rule with conditions takes an issue as new when the first event that meets
    /// them arrives, for example when an issue known from staging reaches production.
    /// </summary>
    /// <param name="isNew">Whether the issue itself did not exist before.</param>
    /// <param name="newEvents">Events that just arrived. Rules with conditions need them.</param>
    Task EvaluateNewIssueAsync(Issue issue, bool isNew = true, EventIdRange? newEvents = null);

    /// <summary>
    /// Fires the rules for issues that came back. A rule with conditions fires when the first event that meets them
    /// arrives, which can be later than the one that opened the issue.
    /// </summary>
    /// <param name="cameBack">Whether the events that just arrived opened the issue, rather than earlier ones.</param>
    /// <param name="newEvents">Events that just arrived. Rules with conditions need them.</param>
    Task EvaluateRegressionAsync(Issue issue, bool cameBack = true, EventIdRange? newEvents = null);

    /// <summary>Fires the rules that count events or affected users.</summary>
    Task EvaluateFrequencyAsync(Issue issue);

    /// <summary>Fires the rules for scheduled jobs after a run that failed, or that did not start or end in time.</summary>
    Task EvaluateMonitorAsync(CronMonitor monitor, CronCheckIn failure);
}
