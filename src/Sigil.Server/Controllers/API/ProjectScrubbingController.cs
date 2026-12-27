using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Scrubbing;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:int}/scrubbing")]
public class ProjectScrubbingController(IProjectScrubbingService scrubbingService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet]
    public async Task<IActionResult> Get(int projectId) => Ok(await scrubbingService.GetAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(ProjectConfig), "projectId")]
    [HttpPut]
    public async Task<IActionResult> Set(int projectId, [FromBody] ScrubbingSettings settings)
    {
        try
        {
            return Ok(await scrubbingService.SetAsync(projectId, settings));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}
