using Sigil.Domain.Entities;
using Sigil.Domain.Ingestion;

namespace Sigil.Application.Interfaces;

public interface IReleaseService
{
    Task<List<Release>> BulkGetOrCreateReleasesAsync(int projectId, List<ParsedEvent> parsedEvents);

    /// <summary>Returns the releases with the given names, after creating those that do not exist yet.</summary>
    /// <param name="firstSeen">When each release was first seen, by its name.</param>
    Task<List<Release>> GetOrCreateReleasesAsync(int projectId, IReadOnlyDictionary<string, DateTime> firstSeen);
}