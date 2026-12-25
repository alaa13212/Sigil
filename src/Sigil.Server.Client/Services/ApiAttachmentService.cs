using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Attachments;

namespace Sigil.Server.Client.Services;

public class ApiAttachmentService(HttpClient http) : IAttachmentService
{
    public static string DownloadPath(long eventId, long attachmentId) => $"api/events/{eventId}/attachments/{attachmentId}";

    public async Task<List<AttachmentResponse>> GetAttachmentsAsync(long eventId) =>
        await http.GetFromJsonAsync<List<AttachmentResponse>>($"api/events/{eventId}/attachments") ?? [];

    public async Task<AttachmentContent?> OpenAsync(long eventId, long attachmentId)
    {
        var response = await http.GetAsync(DownloadPath(eventId, attachmentId), HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode) return null;

        return new AttachmentContent(
            response.Content.Headers.ContentDisposition?.FileNameStar ?? "attachment",
            response.Content.Headers.ContentLength ?? 0,
            await response.Content.ReadAsStreamAsync());
    }
}
