using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
public class AuditLogController(IAuditLogService auditLog) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanAccessAdmin)]
    [HttpGet("api/admin/audit-log")]
    public async Task<IActionResult> List([FromQuery] string? search = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 50) =>
        Ok(await auditLog.GetAsync(null, search, Math.Max(1, page), Math.Clamp(pageSize, 1, 100)));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [HttpGet("api/projects/{projectId:int}/audit-log")]
    public async Task<IActionResult> ListForProject(int projectId, [FromQuery] string? search = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 50) =>
        Ok(await auditLog.GetAsync(projectId, search, Math.Max(1, page), Math.Clamp(pageSize, 1, 100)));
}
