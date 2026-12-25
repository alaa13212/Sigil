using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Projects;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Auth;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/projects")]
[Authorize]
public class ProjectsController(IProjectService projectService, IProjectEntityAccess projectEntityAccess, IProjectConfigEditorService projectConfigEditorService, IUserAccessService userAccess) : SigilController
{
    /// <summary>The projects the caller can see. The API key is only included for those they manage.</summary>
    [AnySignedInUser("Lists the projects the caller can see.")]
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var access = await userAccess.GetAccessAsync();
        var projects = await projectService.GetProjectListAsync();

        // The ingestion key is a secret, so a script token receives the list without it.
        var isToken = User.Identity?.AuthenticationType == ApiTokenAuthenticationHandler.SchemeName;

        return Ok(projects
            .Where(p => access.OnProject(p.Id, SigilPermissions.CanViewProject))
            .Select(p => !isToken && access.OnProject(p.Id, SigilPermissions.CanManageProject) ? p : p with { ApiKey = "" })
            .ToList());
    }

    [AnySignedInUser("Lists the projects the caller can see.")]
    [HttpGet("overviews")]
    public async Task<IActionResult> Overviews([FromQuery] int days = 7)
    {
        return Ok(await projectService.GetAllProjectOverviewsAsync(Math.Clamp(days, 1, 90)));
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [CookieOnly]
    [HttpGet("{projectId:int}")]
    public async Task<IActionResult> Get(int projectId)
    {
        var detail = await projectService.GetProjectDetailAsync(projectId);
        return detail is not null ? Ok(detail) : NotFound();
    }

    [AnySignedInUser("Refuses a team the caller does not manage, and no team unless they are an administrator.")]
    [Audited(typeof(Project))]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateProjectRequest request)
    {
        var access = await userAccess.GetAccessAsync();
        var allowed = request.TeamId is { } teamId ? access.OnTeam(teamId, SigilPermissions.CanManageTeam) : access.IsAdmin;
        if (!allowed)
            return Forbid();

        var project = await projectService.CreateProjectAsync(request.Name, request.Platform, request.TeamId);
        return CreatedAtAction(nameof(Get), new { projectId = project.Id },
            new ProjectResponse(project.Id, project.Name, project.Platform, project.ApiKey));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(Project), "projectId=Id")]
    [HttpPut("{projectId:int}")]
    public async Task<IActionResult> Update(int projectId, [FromBody] UpdateProjectRequest request)
    {
        var existing = await projectEntityAccess.GetProjectByIdAsync(projectId);
        if (existing is null)
            return NotFound();

        var project = await projectService.UpdateProjectAsync(projectId, request.Name);
        return Ok(new ProjectResponse(project.Id, project.Name, project.Platform, project.ApiKey));
    }

    [Authorize(Policy = SigilPermissions.CanDeleteProject)]
    [Audited(typeof(Project), "projectId=Id")]
    [HttpDelete("{projectId:int}")]
    public async Task<IActionResult> Delete(int projectId)
    {
        var deleted = await projectService.DeleteProjectAsync(projectId);
        return deleted ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(Project), "projectId=Id")]
    [HttpPost("{projectId:int}/rotate-key")]
    public async Task<IActionResult> RotateKey(int projectId)
    {
        var existing = await projectEntityAccess.GetProjectByIdAsync(projectId);
        if (existing is null)
            return NotFound();

        var newKey = await projectService.RotateApiKeyAsync(projectId);
        return Ok(new { apiKey = newKey });
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [HttpGet("{projectId:int}/config")]
    public async Task<IActionResult> GetConfig(int projectId)
        => Ok(await projectConfigEditorService.GetAllAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(ProjectConfig), "projectId", "key")]
    [HttpPut("{projectId:int}/config/{key}")]
    public async Task<IActionResult> SetConfig(int projectId, string key, [FromBody] SetConfigValueRequest request)
    {
        await projectConfigEditorService.SetAsync(projectId, key, request.Value);
        return NoContent();
    }
}
