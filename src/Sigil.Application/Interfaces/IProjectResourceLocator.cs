using Sigil.Application.Authorization;

namespace Sigil.Application.Interfaces;

/// <summary>Server-side only. Finds the project that owns a resource, so access to it can be checked.</summary>
public interface IProjectResourceLocator
{
    /// <summary>Returns the id of the owning project, or <c>null</c> when there is no such resource.</summary>
    /// <param name="resource">Kind of the resource.</param>
    /// <param name="id">Its id as written in the route.</param>
    Task<int?> FindProjectIdAsync(ProjectResource resource, string id);
}
