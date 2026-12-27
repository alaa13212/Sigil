using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Sigil.Application.Interfaces;

namespace Sigil.Server.Controllers.Filters;

/// <summary>Lets Symbolicator in, with the token Sigil sent it for the project.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SymbolicatorAuthorizeAttribute : Attribute, IAuthorizationFilter
{
    private const string Scheme = "Bearer ";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        string header = context.HttpContext.Request.Headers.Authorization.ToString();
        int projectId = Convert.ToInt32(context.RouteData.Values["projectId"], CultureInfo.InvariantCulture);
        if (!header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            || !context.HttpContext.RequestServices.GetRequiredService<ISymbolicatorAccess>().IsValid(projectId, header[Scheme.Length..].Trim()))
            context.Result = new UnauthorizedResult();
    }
}
