using Sigil.Application.Services;

namespace Sigil.Application.Interfaces;

/// <summary>Adds sessions to the totals of their release. Cheap, as an application may report one for every page view.</summary>
public interface ISessionRecorder
{
    void Record(int projectId, IReadOnlyList<SessionUpdate> updates);
}
