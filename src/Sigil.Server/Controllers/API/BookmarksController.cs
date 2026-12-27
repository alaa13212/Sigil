using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize]
public class BookmarksController(IBookmarkService bookmarkService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [NotAudited("Issue activity, which the issue shows itself.")]
    [HttpPost("api/issues/{id:int}/bookmark")]
    public async Task<IActionResult> Toggle(int id)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var isBookmarked = await bookmarkService.ToggleBookmarkAsync(id, userId.Value);
        return Ok(new { isBookmarked });
    }

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Issue, "id")]
    [HttpGet("api/issues/{id:int}/bookmark")]
    public async Task<IActionResult> Status(int id)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var isBookmarked = await bookmarkService.IsBookmarkedAsync(id, userId.Value);
        return Ok(new { isBookmarked });
    }

    [AnySignedInUser("Lists the caller's own bookmarks in projects they can see.")]
    [HttpGet("api/bookmarks")]
    public async Task<IActionResult> List()
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var issues = await bookmarkService.GetBookmarkedIssuesAsync(userId.Value);
        return Ok(issues);
    }

}
