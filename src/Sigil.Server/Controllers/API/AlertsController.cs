using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Alerts;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class AlertsController(IAlertService alertService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/alert-rules")]
    public async Task<IActionResult> ListRules(int projectId) =>
        Ok(await alertService.GetRulesForProjectAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AlertRule), "projectId")]
    [HttpPost("api/projects/{projectId:int}/alert-rules")]
    public async Task<IActionResult> CreateRule(int projectId, [FromBody] CreateAlertRuleRequest request)
    {
        if (!await MayUseChannelAsync(projectId, request.AlertChannelId))
            return BadRequest(new { error = ChannelRefusal });

        if (AlertRuleCheck.Problem(request) is { } problem)
            return BadRequest(new { error = problem });

        var rule = await alertService.CreateRuleAsync(projectId, request);
        return CreatedAtAction(nameof(ListRules), new { projectId }, rule);
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AlertRule), "projectId", "id")]
    [HttpPut("api/projects/{projectId:int}/alert-rules/{id:int}")]
    public async Task<IActionResult> UpdateRule(int projectId, int id, [FromBody] UpdateAlertRuleRequest request)
    {
        if (!await MayUseChannelAsync(projectId, request.AlertChannelId))
            return BadRequest(new { error = ChannelRefusal });

        if (AlertRuleCheck.Problem(request) is { } problem)
            return BadRequest(new { error = problem });

        var rule = await alertService.UpdateRuleAsync(projectId, id, request);
        return rule is not null ? Ok(rule) : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AlertRule), "projectId", "id")]
    [HttpDelete("api/projects/{projectId:int}/alert-rules/{id:int}")]
    public async Task<IActionResult> DeleteRule(int projectId, int id)
    {
        var deleted = await alertService.DeleteRuleAsync(projectId, id);
        return deleted ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(AlertRule), "projectId", "id")]
    [HttpPatch("api/projects/{projectId:int}/alert-rules/{id:int}/toggle")]
    public async Task<IActionResult> ToggleRule(int projectId, int id, [FromBody] ToggleRequest body)
    {
        var success = await alertService.ToggleRuleAsync(projectId, id, body.Enabled);
        return success ? Ok() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [NotAudited("Sends a message and changes nothing.")]
    [HttpPost("api/projects/{projectId:int}/alert-rules/{id:int}/test")]
    public async Task<IActionResult> TestRule(int projectId, int id)
    {
        try
        {
            await alertService.SendTestAlertAsync(projectId, id);
            return Ok(new { message = "Test alert sent." });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/alert-history")]
    public async Task<IActionResult> History(
        int projectId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50) =>
        Ok(await alertService.GetAlertHistoryAsync(projectId, page, Math.Clamp(pageSize, 1, 100)));

    private const string ChannelRefusal = "Only an administrator can send alerts to a channel this project does not use yet.";

    /// <summary>Channels belong to the instance, so an admin of a team can only reuse those the project already has.</summary>
    private async Task<bool> MayUseChannelAsync(int projectId, int channelId) =>
        User.IsInRole("Admin") || (await alertService.GetRulesForProjectAsync(projectId)).Any(r => r.AlertChannelId == channelId);
}

public record ToggleRequest(bool Enabled);
