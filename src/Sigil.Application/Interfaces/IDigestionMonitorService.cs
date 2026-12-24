using Sigil.Application.Models.Digestion;

namespace Sigil.Application.Interfaces;

public interface IDigestionMonitorService
{
    Task<DigestionStats> GetStatsAsync();
    /// <summary>Failed envelopes grouped by project and error, the most recent group first.</summary>
    Task<List<EnvelopeFailureGroup>> GetFailureGroupsAsync(int limit = 50);
    Task<int> RetryFailedAsync(IEnumerable<long>? ids = null);

    /// <summary>Queues every envelope of one failure group again and returns how many there were.</summary>
    Task<int> RetryFailureGroupAsync(int projectId, string error);
}
