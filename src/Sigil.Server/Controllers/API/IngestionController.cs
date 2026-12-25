using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Enums;
using Sigil.Server.Auditing;
using Sigil.Server.Controllers.Filters;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
public class IngestionController(EnvelopeReceiver receiver, IRateLimiter rateLimiter, IIngestionLossRecorder losses, IProjectConfigService projectConfigService) : SigilController
{
    /// <summary>Unpacked size of a request, which includes the attached files.</summary>
    private const int MaxEnvelopeBytes = 50 * 1024 * 1024;

    [EnvelopeAuthorize]
    [RequestSizeLimit(MaxEnvelopeBytes)]
    [NotAudited("Events of the SDKs.")]
    [HttpPost("api/{projectId:int}/envelope")]
    public async Task<IActionResult> IngestEnvelope(int projectId)
    {
        if (!rateLimiter.TryAcquireRequest(projectId, projectConfigService.RateLimitMaxEventsPerWindow(projectId)))
        {
            losses.Record(projectId, IngestionLossReason.RateLimited);
            return TooManyRequests(TimeSpan.FromSeconds(60));
        }

        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body);

        return receiver.Receive(projectId, body.GetBuffer().AsMemory(0, (int)body.Length)) switch
        {
            EnvelopeReceipt.RateLimited => TooManyRequests(TimeSpan.FromSeconds(60)),
            EnvelopeReceipt.QueueFull => TooManyRequests(TimeSpan.FromSeconds(30)),
            _ => Accepted(),
        };
    }
}
