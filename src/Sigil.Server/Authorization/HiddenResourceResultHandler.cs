using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Sigil.Server.Authorization;

/// <summary>Why access failed when the caller may not even learn that the resource exists.</summary>
public sealed class HiddenResourceReason(IAuthorizationHandler handler) : AuthorizationFailureReason(handler, "Not found.");

/// <summary>Answers 404 instead of 403 for a project, a team or a resource in it that the caller cannot see.</summary>
public sealed class HiddenResourceResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden && authorizeResult.AuthorizationFailure?.FailureReasons.Any(r => r is HiddenResourceReason) == true)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        return _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
