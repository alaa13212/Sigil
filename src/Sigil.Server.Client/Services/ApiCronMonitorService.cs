using System.Net;
using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Monitors;

namespace Sigil.Server.Client.Services;

public class ApiCronMonitorService(HttpClient http) : ICronMonitorService
{
    public async Task<List<CronMonitorResponse>> GetMonitorsAsync(int projectId) =>
        await http.GetFromJsonAsync<List<CronMonitorResponse>>($"api/projects/{projectId}/monitors") ?? [];

    public async Task<CronMonitorResponse?> GetMonitorAsync(int projectId, int monitorId)
    {
        try { return await http.GetFromJsonAsync<CronMonitorResponse>($"api/projects/{projectId}/monitors/{monitorId}"); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound) { return null; }
    }

    public async Task<PagedResponse<CronCheckInResponse>> GetCheckInsAsync(int projectId, int monitorId, int page = 1, int pageSize = 50) =>
        await http.GetFromJsonAsync<PagedResponse<CronCheckInResponse>>($"api/projects/{projectId}/monitors/{monitorId}/check-ins?page={page}&pageSize={pageSize}")
        ?? new PagedResponse<CronCheckInResponse>([], 0, page, pageSize);

    public async Task<bool> DeleteAsync(int projectId, int monitorId) =>
        (await http.DeleteAsync($"api/projects/{projectId}/monitors/{monitorId}")).IsSuccessStatusCode;
}
