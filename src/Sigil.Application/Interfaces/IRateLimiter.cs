namespace Sigil.Application.Interfaces;

public interface IRateLimiter
{
    /// <summary>Takes a request from the request limit of a project, which counts every request whatever it holds.</summary>
    bool TryAcquireRequest(int projectId, int? projectEventLimit = null);

    /// <summary>Takes an event from the event limits of a project and of the whole server.</summary>
    bool TryAcquire(int projectId, int? projectLimit = null);
}
