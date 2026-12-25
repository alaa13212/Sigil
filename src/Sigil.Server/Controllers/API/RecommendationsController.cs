using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/projects/{projectId:int}/recommendations")]
[Authorize(Policy = SigilPermissions.CanViewProject)]
public class RecommendationsController(IRecommendationService recommendationService, IProjectEntityAccess projectEntityAccess) : SigilController
{
    [HttpGet("count")]
    public async Task<IActionResult> Count(int projectId)
    {
        return Ok(await recommendationService.GetRecommendationCountAsync(projectId));
    }

    [HttpGet]
    public async Task<IActionResult> List(int projectId)
    {
        return Ok(await recommendationService.GetRecommendationsAsync(projectId));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [NotAudited("Changes no setting.")]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(int projectId)
    {
        Project? project = await projectEntityAccess.GetProjectByIdAsync(projectId);
        if (project is null)
            return NotFound();
        
        await recommendationService.RunAnalyzersAsync(projectId);
        return Ok(await recommendationService.GetRecommendationsAsync(projectId));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [OwnedByProject(ProjectResource.Recommendation, "id")]
    [NotAudited("Changes no setting.")]
    [HttpPut("/api/recommendations/{id:int}/dismiss")]
    public async Task<IActionResult> Dismiss(int id)
    {
        await recommendationService.DismissAsync(id);
        return NoContent();
    }
}
