using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
[Route("api/search")]
public class SearchController(ISearchService searchService) : SigilController
{
    [AnySignedInUser("Searches the projects the caller can see.")]
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string q, [FromQuery] int? projectId)
    {
        if (string.IsNullOrWhiteSpace(q)) return Ok(new { issues = Array.Empty<object>(), releases = Array.Empty<object>() });

        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var results = await searchService.SearchAsync(q, projectId);
        return Ok(results);
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [HttpGet("~/api/projects/{projectId:int}/tag-suggestions")]
    public async Task<IActionResult> SuggestTags(int projectId, [FromQuery] string? key, [FromQuery] string? prefix)
    {
        return Ok(await searchService.SuggestTagsAsync(projectId, key, prefix));
    }

}
