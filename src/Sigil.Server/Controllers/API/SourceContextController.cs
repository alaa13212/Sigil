using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class SourceContextController(ISourceCodeService sourceCodeService, ISuspectCommitService suspectCommits) : SigilController
{
    /// <summary>Commits that likely caused an issue. Empty if there are none, or if the project has no repository.</summary>
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "issueId")]
    [HttpGet("api/issues/{issueId:int}/suspect-commits")]
    public async Task<IActionResult> GetSuspectCommits(int issueId) => Ok(await suspectCommits.FindAsync(issueId));

    /// <summary>
    /// Fetches source context for a stack frame within an event.
    /// The server resolves the project and commit SHA from the event's release automatically.
    /// </summary>
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Event, "eventId")]
    [HttpGet("api/events/{eventId:long}/source-context")]
    public async Task<IActionResult> GetSourceContext(
        long eventId,
        [FromQuery] string filename,
        [FromQuery] int line,
        [FromQuery] int? column)
    {
        var result = await sourceCodeService.GetSourceContextForEventAsync(eventId, filename, line, column);
        return result is not null ? Ok(result) : NotFound();
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("api/projects/{projectId:int}/commits/{commitSha}")]
    public async Task<IActionResult> GetCommitInfo(int projectId, string commitSha)
    {
        var result = await sourceCodeService.GetCommitInfoAsync(projectId, commitSha);
        return result is not null ? Ok(result) : NotFound();
    }
}
