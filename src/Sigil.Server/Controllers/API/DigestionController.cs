using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Auditing;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Authorize(Policy = SigilPermissions.CanAccessAdmin)]
public class DigestionController(IDigestionMonitorService monitorService) : SigilController
{
    [HttpGet("api/admin/digestion/stats")]
    public async Task<IActionResult> GetStats()
        => Ok(await monitorService.GetStatsAsync());

    [HttpGet("api/admin/digestion/failures")]
    public async Task<IActionResult> GetFailureGroups([FromQuery] int limit = 50)
        => Ok(await monitorService.GetFailureGroupsAsync(Math.Clamp(limit, 1, 200)));

    [NotAudited("Processes events again and changes no setting.")]
    [HttpPost("api/admin/digestion/retry")]
    public async Task<IActionResult> RetryFailed([FromBody] RetryRequest? request = null)
    {
        var count = request is { ProjectId: { } projectId, Error: { } error }
            ? await monitorService.RetryFailureGroupAsync(projectId, error)
            : await monitorService.RetryFailedAsync(request?.Ids);
        return Ok(new { retriedCount = count });
    }

    public class RetryRequest
    {
        public List<long>? Ids { get; set; }

        /// <summary>With <see cref="Error"/>, retries one failure group instead of <see cref="Ids"/>.</summary>
        public int? ProjectId { get; set; }
        public string? Error { get; set; }
    }
}
