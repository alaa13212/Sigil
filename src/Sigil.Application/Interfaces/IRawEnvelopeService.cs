using Sigil.Domain.Entities;

namespace Sigil.Application.Interfaces;

public interface IRawEnvelopeService
{
    Task StoreAsync(int projectId, string rawData, DateTime receivedAt);

    /// <summary>Stores envelopes and returns how many. One the database refuses is dropped without the others.</summary>
    Task<int> BulkStoreAsync(IEnumerable<(int ProjectId, string RawData, DateTime ReceivedAt)> items);
    Task<List<RawEnvelope>> FetchUnprocessedAsync(int batchSize);
    Task DeleteAsync(IEnumerable<long> ids);
    Task BulkMarkFailedAsync(IEnumerable<(long Id, string Error)> failures);
    Task<int> RetryFailedAsync(IEnumerable<long>? ids = null);

    /// <summary>Clears the failure of every envelope of a project that failed with <paramref name="error"/>.</summary>
    Task<int> RetryFailureGroupAsync(int projectId, string error);
}
