using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.AuditLog;

namespace Sigil.Server.Auditing;

/// <summary>
/// Records in the audit log what an endpoint changes. Compares the rows it can reach before and after it ran, so the
/// log tells what really changed. An endpoint that writes needs this or <see cref="NotAuditedAttribute"/>.
/// </summary>
/// <param name="entity">Type of the rows.</param>
/// <param name="keys">
/// Route parameters that say which rows, such as <c>projectId</c>, or <c>id=ConnectionId</c> if the property has another
/// name. <see cref="Caller"/> stands for the id of the user.
/// </param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class AuditedAttribute(Type entity, params string[] keys) : Attribute, IAsyncActionFilter
{
    public const string Caller = "@user";

    public Type Entity { get; } = entity;
    public IReadOnlyList<string> Keys { get; } = keys;

    /// <summary>Properties of the entity that the keys are compared with.</summary>
    public IEnumerable<string> PropertyNames => Keys.Select(PropertyOf);

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!Guid.TryParse(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await next();
            return;
        }

        var trail = context.HttpContext.RequestServices.GetRequiredService<IAuditTrail>();
        var before = await trail.TakeSnapshotAsync(new AuditScope(Entity, ReadKeys(context, userId)));
        var executed = await next();
        try
        {
            await trail.RecordChangesAsync(userId, before, IdOf(executed.Result));
        }
        catch (Exception ex)
        {
            // The change is made, so an error would only make the caller try it again
            context.HttpContext.RequestServices.GetRequiredService<ILogger<AuditedAttribute>>()
                .LogError(ex, "{Method} {Path} by {UserId} is missing in the audit log", context.HttpContext.Request.Method, context.HttpContext.Request.Path, userId);
        }
    }

    private Dictionary<string, string> ReadKeys(ActionExecutingContext context, Guid userId)
    {
        var values = new Dictionary<string, string>();
        foreach (string key in Keys)
        {
            string source = key.Split('=')[0];
            values[PropertyOf(key)] = source == Caller ? userId.ToString() : context.RouteData.Values[source]!.ToString()!;
        }

        return values;
    }

    private static string PropertyOf(string key) =>
        key.Split('=') is [_, var property] ? property : char.ToUpperInvariant(key[0]) + key[1..];

    /// <summary>The id of what a request created, if its answer has one of the entity's kind.</summary>
    private string? IdOf(IActionResult? result)
    {
        object? id = (result as ObjectResult)?.Value is { } value ? value.GetType().GetProperty("Id")?.GetValue(value) : null;
        return id is not null && Entity.GetProperty("Id")?.PropertyType == id.GetType() ? id.ToString() : null;
    }
}
