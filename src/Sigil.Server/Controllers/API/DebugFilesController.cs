using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Auditing;
using Sigil.Server.Controllers.Filters;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:int}/debug-files")]
public class DebugFilesController(IDebugFileService debugFiles) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet]
    public async Task<IActionResult> List(int projectId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25) => Ok(await debugFiles.ListAsync(projectId, page, pageSize));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [NotAudited("Output of a build, like the releases.")]
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(int projectId, long id) => await debugFiles.DeleteAsync(projectId, id) ? NoContent() : NotFound();
}

/// <summary>Where Symbolicator finds the debug files of a project, in the form it knows from Sentry.</summary>
[ApiController]
[AllowAnonymous]
[SymbolicatorAuthorize]
[Route("api/symbolicator/{projectId:int}/files")]
public class SymbolicatorFilesController(IDebugFileStore debugFiles) : ControllerBase
{
    /// <summary>Lists the files for a debug ID, or sends the one with an id.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(int projectId, [FromQuery] long? id, [FromQuery(Name = "debug_id")] string? debugId, CancellationToken ct)
    {
        if (id is { } fileId)
            return await debugFiles.OpenAsync(projectId, fileId, ct) is { } content ? File(content, "application/octet-stream") : NotFound();

        var found = debugId is null ? [] : await debugFiles.FindAsync(projectId, debugId);
        return Ok(found.Select(f => new { id = f.Id.ToString(CultureInfo.InvariantCulture), symbolType = f.SymbolType }));
    }
}
