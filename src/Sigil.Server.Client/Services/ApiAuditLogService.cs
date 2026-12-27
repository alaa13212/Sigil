using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.AuditLog;

namespace Sigil.Server.Client.Services;

public class ApiAuditLogService(HttpClient http) : IAuditLogService
{
    public async Task<PagedResponse<AuditLogEntryResponse>> GetAsync(int? projectId, string? search = null, int page = 1, int pageSize = 50)
    {
        string path = projectId is null ? "api/admin/audit-log" : $"api/projects/{projectId}/audit-log";
        return await http.GetFromJsonAsync<PagedResponse<AuditLogEntryResponse>>($"{path}?page={page}&pageSize={pageSize}&search={Uri.EscapeDataString(search ?? "")}")
            ?? new PagedResponse<AuditLogEntryResponse>([], 0, page, pageSize);
    }
}
