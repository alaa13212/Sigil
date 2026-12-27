using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.AutoTags;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class AutoTagController(IAutoTagService autoTagService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/auto-tags")]
    public async Task<IActionResult> GetRules(int projectId)
    {
        var rules = await autoTagService.GetRulesForProjectAsync(projectId);
        return Ok(rules);
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AutoTagRule), "projectId")]
    [HttpPost("api/projects/{projectId:int}/auto-tags")]
    public async Task<IActionResult> CreateRule(int projectId, [FromBody] CreateAutoTagRuleRequest request)
    {
        var rule = await autoTagService.CreateRuleAsync(projectId, request);
        return Ok(rule);
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AutoTagRule), "projectId", "id")]
    [HttpPut("api/projects/{projectId:int}/auto-tags/{id:int}")]
    public async Task<IActionResult> UpdateRule(int projectId, int id, [FromBody] UpdateAutoTagRuleRequest request)
    {
        var updated = await autoTagService.UpdateRuleAsync(projectId, id, request);
        return updated is not null ? Ok(updated) : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AutoTagRule), "projectId", "id")]
    [HttpDelete("api/projects/{projectId:int}/auto-tags/{id:int}")]
    public async Task<IActionResult> DeleteRule(int projectId, int id)
    {
        var deleted = await autoTagService.DeleteRuleAsync(projectId, id);
        return deleted ? NoContent() : NotFound();
    }
}
