using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.MergeSets;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class MergeSetsController(IMergeSetService mergeSetService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpPost("api/projects/{projectId:int}/merge-sets")]
    public async Task<IActionResult> Create(int projectId, [FromBody] CreateMergeSetRequest request)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();
        try
        {
            var result = await mergeSetService.CreateAsync(projectId, request.IssueIds, userId.Value);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.MergeSet, "id")]
    [HttpGet("api/merge-sets/{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var result = await mergeSetService.GetByIdAsync(id);
        return result is not null ? Ok(result) : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.MergeSet, "id")]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpPost("api/merge-sets/{id:int}/issues/bulk")]
    public async Task<IActionResult> BulkAddIssues(int id, [FromBody] BulkAddIssuesToMergeSetRequest request)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();
        try
        {
            var result = await mergeSetService.BulkAddIssuesAsync(id, request.IssueIds, userId.Value);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.MergeSet, "id")]
    [OwnedByProject(ProjectResource.Issue, "issueId")]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpDelete("api/merge-sets/{id:int}/issues/{issueId:int}")]
    public async Task<IActionResult> RemoveIssue(int id, int issueId)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();
        try
        {
            await mergeSetService.RemoveIssueAsync(id, issueId, userId.Value);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.MergeSet, "id")]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpPut("api/merge-sets/{id:int}/primary")]
    public async Task<IActionResult> SetPrimary(int id, [FromBody] SetPrimaryRequest request)
    {
        try
        {
            await mergeSetService.SetPrimaryAsync(id, request.IssueId);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

}
