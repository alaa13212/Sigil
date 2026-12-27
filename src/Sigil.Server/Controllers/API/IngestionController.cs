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

        return Answer(receiver.Receive(projectId, await ReadAsync(Request.Body)), Accepted());
    }

    /// <summary>Takes the crash reports of Crashpad and Breakpad, which send the memory of the process as a form.</summary>
    [EnvelopeAuthorize]
    [RequestSizeLimit(MaxEnvelopeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxEnvelopeBytes)]
    [NotAudited("Events of the SDKs.")]
    [HttpPost("api/{projectId:int}/minidump")]
    public async Task<IActionResult> IngestMinidump(int projectId, [FromServices] IDateTime dateTime)
    {
        if (!rateLimiter.TryAcquireRequest(projectId, projectConfigService.RateLimitMaxEventsPerWindow(projectId)))
        {
            losses.Record(projectId, IngestionLossReason.RateLimited);
            return TooManyRequests(TimeSpan.FromSeconds(60));
        }

        if (!Request.HasFormContentType) return BadRequest("Send a form with the file upload_file_minidump.");

        var form = await Request.ReadFormAsync();
        var files = new List<MinidumpUploadFile>();
        foreach (var file in form.Files)
        {
            await using var content = file.OpenReadStream();
            files.Add(new MinidumpUploadFile(file.Name, file.FileName, file.ContentType, await ReadAsync(content)));
        }

        return MinidumpUpload.Read(files, form[MinidumpUpload.EventField], dateTime.UtcNow) is { } envelope
            ? Answer(receiver.Receive(projectId, envelope), Content(Guid.Parse(envelope.ReadEventId()!).ToString()))
            : BadRequest("The form has no file upload_file_minidump with a minidump.");
    }

    private IActionResult Answer(EnvelopeReceipt receipt, IActionResult accepted) => receipt switch
    {
        EnvelopeReceipt.RateLimited => TooManyRequests(TimeSpan.FromSeconds(60)),
        EnvelopeReceipt.QueueFull => TooManyRequests(TimeSpan.FromSeconds(30)),
        _ => accepted,
    };

    private static async Task<ReadOnlyMemory<byte>> ReadAsync(Stream content)
    {
        using var bytes = new MemoryStream();
        await content.CopyToAsync(bytes);
        return bytes.GetBuffer().AsMemory(0, (int)bytes.Length);
    }
}
