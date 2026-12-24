using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Teams;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/teams")]
[Authorize]
public class TeamsController(ITeamService teamService, UserManager<User> userManager, IUserAccessService userAccess) : SigilController
{
    /// <summary>The caller's teams, or every team for an administrator.</summary>
    [AnySignedInUser("Lists the caller's own teams.")]
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var teams = await teamService.GetTeamsAsync();
        var access = await userAccess.GetAccessAsync();
        return Ok(teams.Where(t => access.OnTeam(t.Id, SigilPermissions.CanViewTeam)));
    }

    [Authorize(Policy = SigilPermissions.CanViewTeam)]
    [HttpGet("{teamId:int}")]
    public async Task<IActionResult> Get(int teamId)
    {
        var detail = await teamService.GetTeamDetailAsync(teamId);
        return detail is not null ? Ok(detail) : NotFound();
    }

    [AnySignedInUser("Creates a team that the caller then owns.")]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTeamRequest request)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Unauthorized();

        try
        {
            var team = await teamService.CreateTeamAsync(request.Name, user.Id);
            return CreatedAtAction(nameof(Get), new { teamId = team.Id }, team);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [HttpPut("{teamId:int}")]
    public async Task<IActionResult> Update(int teamId, [FromBody] CreateTeamRequest request)
    {
        try
        {
            var result = await teamService.UpdateTeamAsync(teamId, request.Name);
            return result is not null ? Ok(result) : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [HttpDelete("{teamId:int}")]
    public async Task<IActionResult> Delete(int teamId)
    {
        var deleted = await teamService.DeleteTeamAsync(teamId);
        return deleted ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [HttpPost("{teamId:int}/members")]
    public async Task<IActionResult> AddMember(int teamId, [FromBody] AddTeamMemberRequest request)
    {
        var added = await teamService.AddMemberAsync(teamId, request.UserId, request.Role);
        return added ? Ok() : BadRequest(new { errors = new[] { "Could not add member. User may already be a member." } });
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [HttpDelete("{teamId:int}/members/{userId:guid}")]
    public async Task<IActionResult> RemoveMember(int teamId, Guid userId)
    {
        var removed = await teamService.RemoveMemberAsync(teamId, userId);
        return removed ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [HttpPut("{teamId:int}/members/{userId:guid}")]
    public async Task<IActionResult> UpdateMemberRole(int teamId, Guid userId, [FromBody] UpdateMemberRoleRequest request)
    {
        var updated = await teamService.UpdateMemberRoleAsync(teamId, userId, request.Role);
        return updated ? Ok() : NotFound();
    }
}

public record UpdateMemberRoleRequest(TeamRole Role);
