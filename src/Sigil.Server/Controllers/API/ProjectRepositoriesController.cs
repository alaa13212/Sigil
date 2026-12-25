using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Auth;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:int}/repositories")]
public class ProjectRepositoriesController(ISourceCodeService sourceCodeService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [CookieOnly]
    [HttpGet]
    public async Task<IActionResult> List(int projectId) =>
        Ok(await sourceCodeService.GetRepositoriesAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(ProjectRepository), "projectId")]
    [HttpPost]
    public async Task<IActionResult> Link(int projectId, [FromBody] LinkRepositoryRequest request)
    {
        // The access token of a provider may read far more than this project should show
        if (!User.IsInRole("Admin") && (await sourceCodeService.GetRepositoriesAsync(projectId)).All(r => r.ProviderId != request.ProviderId))
            return BadRequest(new { error = "Only an administrator can link a repository through a provider this project does not use yet." });

        var repo = await sourceCodeService.LinkRepositoryAsync(projectId, request);
        return CreatedAtAction(nameof(List), new { projectId }, repo);
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(ProjectRepository), "projectId", "repositoryId=Id")]
    [HttpDelete("{repositoryId:int}")]
    public async Task<IActionResult> Unlink(int projectId, int repositoryId)
    {
        var deleted = await sourceCodeService.UnlinkRepositoryAsync(projectId, repositoryId);
        return deleted ? NoContent() : NotFound();
    }
}
