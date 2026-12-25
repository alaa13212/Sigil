using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.NormalizationRules;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class NormalizationRulesController(INormalizationRuleService service) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/normalization-rules")]
    public async Task<IActionResult> List(int projectId)
    {
        return Ok(await service.GetRulesAsync(projectId));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(TextNormalizationRule), "projectId")]
    [HttpPost("api/projects/{projectId:int}/normalization-rules")]
    public async Task<IActionResult> Create(int projectId, [FromBody] CreateNormalizationRuleRequest request)
    {
        return Ok(await service.CreateRuleAsync(projectId, request));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(TextNormalizationRule), "projectId", "id")]
    [HttpPut("api/projects/{projectId:int}/normalization-rules/{id:int}")]
    public async Task<IActionResult> Update(int projectId, int id, [FromBody] UpdateNormalizationRuleRequest request)
    {
        var result = await service.UpdateRuleAsync(projectId, id, request);
        return result is not null ? Ok(result) : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(TextNormalizationRule), "projectId", "id")]
    [HttpDelete("api/projects/{projectId:int}/normalization-rules/{id:int}")]
    public async Task<IActionResult> Delete(int projectId, int id)
    {
        var deleted = await service.DeleteRuleAsync(projectId, id);
        return deleted ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/normalization-rules/default-updates")]
    public async Task<IActionResult> ListDefaultUpdates(int projectId)
    {
        return Ok(await service.GetDefaultRuleUpdatesAsync(projectId));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(TextNormalizationRule), "projectId")]
    [HttpPost("api/projects/{projectId:int}/normalization-rules/default-updates")]
    public async Task<IActionResult> ApplyDefaultUpdates(int projectId, [FromBody] ApplyDefaultRulesRequest request)
    {
        return Ok(await service.ApplyDefaultRuleUpdatesAsync(projectId, request));
    }
}
