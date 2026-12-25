using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/issues/{issueId:int}/external-links")]
public class ExternalIssueLinksController(IIssueTrackerService issueTrackerService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "issueId")]
    [HttpGet]
    public async Task<IActionResult> List(int issueId) =>
        Ok(await issueTrackerService.GetLinksAsync(issueId));

    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [OwnedByProject(ProjectResource.Issue, "issueId")]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpPost]
    public async Task<IActionResult> Create(int issueId, [FromBody] CreateExternalIssueLinkRequest request)
    {
        try
        {
            var created = await issueTrackerService.CreateExternalIssueAsync(issueId, request);
            return StatusCode(201, created);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}

[ApiController]
[Authorize]
[Route("api/projects/{projectId:int}/external-links")]
public class ProjectExternalLinksController(IIssueTrackerService issueTrackerService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanEditIssue)]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int projectId, int id)
    {
        var deleted = await issueTrackerService.UnlinkAsync(projectId, id);
        return deleted ? NoContent() : NotFound();
    }
}
