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

    /// <summary>Fires the rules for issues that came back.</summary>
    /// <param name="newEvents">Events that just arrived. Rules with conditions need them.</param>
    Task EvaluateRegressionAsync(Issue issue, EventIdRange? newEvents = null);

    /// <summary>Fires the rules that count events or affected users.</summary>
    Task EvaluateFrequencyAsync(Issue issue);
}
