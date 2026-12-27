using Sigil.Application.Models.Scrubbing;

namespace Sigil.Application.Interfaces;

/// <summary>Settings for removing sensitive data from the events of a project.</summary>
public interface IProjectScrubbingService
{
    Task<ScrubbingSettings> GetAsync(int projectId);

    /// <summary>Stores the settings without blank and repeated entries, and returns them.</summary>
    /// <exception cref="InvalidOperationException">An entry cannot be used.</exception>
    Task<ScrubbingSettings> SetAsync(int projectId, ScrubbingSettings settings);
}
