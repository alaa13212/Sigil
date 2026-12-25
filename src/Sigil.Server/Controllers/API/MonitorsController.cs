using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:int}/monitors")]
public class MonitorsController(ICronMonitorService monitorService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet]
    public async Task<IActionResult> List(int projectId) => Ok(await monitorService.GetMonitorsAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int projectId, int id) =>
        await monitorService.GetMonitorAsync(projectId, id) is { } monitor ? Ok(monitor) : NotFound();

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("{id:int}/check-ins")]
    public async Task<IActionResult> CheckIns(int projectId, int id, [FromQuery] int page = 1, [FromQuery] int pageSize = 50) =>
        await monitorService.GetMonitorAsync(projectId, id) is null
            ? NotFound()
            : Ok(await monitorService.GetCheckInsAsync(projectId, id, Math.Max(page, 1), Math.Clamp(pageSize, 1, 100)));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(CronMonitor), "projectId", "id")]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int projectId, int id) =>
        await monitorService.DeleteAsync(projectId, id) ? NoContent() : NotFound();
}
