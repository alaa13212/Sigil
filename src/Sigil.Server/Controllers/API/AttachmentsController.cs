using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

/// <summary>Files of events. Anybody with the key of a project can send them, so a browser must never run what is in them.</summary>
[ApiController]
[Authorize]
[Route("api/events/{eventId:long}/attachments")]
public class AttachmentsController(IAttachmentService attachmentService) : SigilController
{
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Event, "eventId")]
    [HttpGet]
    public async Task<IActionResult> List(long eventId) => Ok(await attachmentService.GetAttachmentsAsync(eventId));

    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Event, "eventId")]
    [OwnedByProject(ProjectResource.Attachment, "id")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Download(long eventId, long id)
    {
        if (await attachmentService.OpenAsync(eventId, id) is not { } file) return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        return File(file.Content, "application/octet-stream", file.Name);
    }

    /// <summary>Shows an image. Its type comes from its first bytes, not from what the SDK said.</summary>
    [Authorize(Policy = SigilPermissions.CanViewProject)]
    [OwnedByProject(ProjectResource.Event, "eventId")]
    [OwnedByProject(ProjectResource.Attachment, "id")]
    [HttpGet("{id:long}/image")]
    public async Task<IActionResult> Image(long eventId, long id)
    {
        if (await attachmentService.OpenAsync(eventId, id) is not { } file) return NotFound();

        var start = new byte[12];
        int read = await file.Content.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false);
        if (DetectImage(start.AsSpan(0, read)) is not { } contentType)
        {
            await file.Content.DisposeAsync();
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        Response.Headers.CacheControl = "private, max-age=3600";
        Response.ContentType = contentType;
        Response.ContentLength = file.Size;
        await using (file.Content)
        {
            await Response.Body.WriteAsync(start.AsMemory(0, read));
            await file.Content.CopyToAsync(Response.Body);
        }

        return new EmptyResult();
    }

    private static string? DetectImage(ReadOnlySpan<byte> start) =>
        start.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : start.StartsWith("GIF8"u8) ? "image/gif"
        : start.Length == 12 && start.StartsWith("RIFF"u8) && start[8..].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;
}
