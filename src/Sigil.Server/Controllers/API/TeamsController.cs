using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Teams;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/teams")]
[Authorize]
public class TeamsController(ITeamService teamService, ITeamRoleService teamRoles, UserManager<User> userManager, IUserAccessService userAccess) : SigilController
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
    [Audited(typeof(Team))]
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
    [Audited(typeof(Team), "teamId=Id")]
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
    [Audited(typeof(Team), "teamId=Id")]
    [HttpDelete("{teamId:int}")]
    public async Task<IActionResult> Delete(int teamId)
    {
        var deleted = await teamService.DeleteTeamAsync(teamId);
        return deleted ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [Audited(typeof(TeamMembership), "teamId")]
    [HttpPost("{teamId:int}/members")]
    public async Task<IActionResult> AddMember(int teamId, [FromBody] AddTeamMemberRequest request)
    {
        if (request.Role is TeamRole.Owner && !await CanManageOwnersAsync(teamId)) return Forbid();

        var added = await teamService.AddMemberAsync(teamId, request.UserId, request.Role);
        return added ? Ok() : BadRequest(new { errors = new[] { "Could not add member. User may already be a member." } });
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [Audited(typeof(TeamMembership), "teamId", "userId")]
    [HttpDelete("{teamId:int}/members/{userId:guid}")]
    public async Task<IActionResult> RemoveMember(int teamId, Guid userId)
    {
        if (await IsOwnerAsync(teamId, userId) && !await CanManageOwnersAsync(teamId)) return Forbid();

        var removed = await teamService.RemoveMemberAsync(teamId, userId);
        return removed ? NoContent() : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanManageTeam)]
    [Audited(typeof(TeamMembership), "teamId", "userId")]
    [HttpPut("{teamId:int}/members/{userId:guid}")]
    public async Task<IActionResult> UpdateMemberRole(int teamId, Guid userId, [FromBody] UpdateMemberRoleRequest request)
    {
        if ((request.Role is TeamRole.Owner || await IsOwnerAsync(teamId, userId)) && !await CanManageOwnersAsync(teamId)) return Forbid();

        var updated = await teamService.UpdateMemberRoleAsync(teamId, userId, request.Role);
        return updated ? Ok() : NotFound();
    }

    private async Task<bool> IsOwnerAsync(int teamId, Guid userId) => await teamRoles.GetUserRoleForTeamAsync(userId, teamId) is TeamRole.Owner;

    /// <summary>Only owners decide who is one. Otherwise an admin of the team could take it over.</summary>
    private async Task<bool> CanManageOwnersAsync(int teamId) => (await userAccess.GetAccessAsync()).OnTeam(teamId, SigilPermissions.CanManageTeamOwners);
}

public record UpdateMemberRoleRequest(TeamRole Role);
