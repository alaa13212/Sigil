using Sigil.Domain.Entities;
using Sigil.Domain.Ingestion;

namespace Sigil.Application.Interfaces;

public interface IReleaseService
{
    Task<List<Release>> BulkGetOrCreateReleasesAsync(int projectId, List<ParsedEvent> parsedEvents);

    /// <summary>Returns the releases with the given names, after creating those that do not exist yet.</summary>
    /// <param name="firstSeen">When each release was first seen, by its name.</param>
    Task<List<Release>> GetOrCreateReleasesAsync(int projectId, IReadOnlyDictionary<string, DateTime> firstSeen);

    /// <summary>
    /// Returns the release with the given name, for a build that uploads before anything runs it. Issues that are
    /// resolved in the next release stay so until its first event.
    /// </summary>
    Task<Release> AnnounceReleaseAsync(int projectId, string rawName, DateTime now);

    /// <summary>Returns when each of the releases was first seen, by its id.</summary>
    Task<Dictionary<int, DateTime>> GetFirstSeenAsync(IReadOnlyCollection<int> releaseIds);
}