using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class OverviewController(IOverviewService overviewService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/ingestion-problems")]
    public async Task<IActionResult> IngestionProblems(int projectId) =>
        Ok(await overviewService.GetIngestionProblemsAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanViewTeam)]
    [HttpGet("api/teams/{teamId:int}/overview")]
    public async Task<IActionResult> Team(int teamId, [FromQuery] int days = 7) =>
        Ok(await overviewService.GetTeamProjectsAsync(teamId, Math.Clamp(days, 1, 90)));
}
