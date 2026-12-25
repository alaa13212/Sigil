using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:int}/upload-tokens")]
public class UploadTokensController(IUploadTokenService tokens) : SigilController
{
    private const int MaxNameLength = 100;

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [HttpGet]
    public async Task<IActionResult> List(int projectId) => Ok(await tokens.ListAsync(projectId));

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(UploadToken), "projectId")]
    [HttpPost]
    public async Task<IActionResult> Create(int projectId, CreateUploadTokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > MaxNameLength)
            return BadRequest(new { error = $"A token needs a name of up to {MaxNameLength} characters." });

        return StatusCode(StatusCodes.Status201Created, await tokens.CreateAsync(projectId, request.Name));
    }

    [Authorize(Policy = SigilPermissions.CanManageProject)]
    [Audited(typeof(UploadToken), "projectId", "id")]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int projectId, int id) =>
        await tokens.DeleteAsync(projectId, id) ? NoContent() : NotFound();
}
