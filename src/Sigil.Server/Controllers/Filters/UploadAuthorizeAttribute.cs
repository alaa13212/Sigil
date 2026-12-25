using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;

namespace Sigil.Server.Controllers.Filters;

/// <summary>
/// Lets a request in that has an upload token. The token decides the project; one that is named in the address has to be
/// the same, so a build with the token of another project fails instead of uploading to the wrong one.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class UploadAuthorizeAttribute : Attribute, IAsyncAuthorizationFilter
{
    private const string Scheme = "Bearer ";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        string header = http.Request.Headers.Authorization.ToString();
        var project = header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            ? await http.RequestServices.GetRequiredService<IUploadAuthenticator>().AuthenticateAsync(header[Scheme.Length..].Trim())
            : null;
        if (project is null)
        {
            context.Result = Problem(StatusCodes.Status401Unauthorized, "This needs an upload token. Create one in the settings of the project, under Uploads.");
            return;
        }

        if (context.RouteData.Values["project"] is string named && !IsNamed(project, named))
        {
            context.Result = WrongProject(project, named);
            return;
        }

        http.Items[typeof(UploadProject)] = project;
    }

    public static bool IsNamed(UploadProject project, string name) =>
        name == project.Id.ToString(CultureInfo.InvariantCulture) || name.Equals(project.Slug, StringComparison.OrdinalIgnoreCase);

    public static ObjectResult WrongProject(UploadProject project, string named) =>
        Problem(StatusCodes.Status403Forbidden, $"The upload token is for the project {project.Id} ({project.Slug}), not for {named}.");

    private static ObjectResult Problem(int status, string detail) => new(new { detail }) { StatusCode = status };
}
