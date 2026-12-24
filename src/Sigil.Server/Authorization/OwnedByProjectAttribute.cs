using Sigil.Application.Authorization;

namespace Sigil.Server.Authorization;

/// <summary>
/// Tells the project permissions which project a route is about when it names a resource instead of the project.
/// The role of the caller is then checked in the project that owns the resource.
/// </summary>
/// <param name="resource">What the route names.</param>
/// <param name="routeKey">Route parameter that holds its id.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OwnedByProjectAttribute(ProjectResource resource, string routeKey) : Attribute
{
    public ProjectResource Resource { get; } = resource;
    public string RouteKey { get; } = routeKey;
}
