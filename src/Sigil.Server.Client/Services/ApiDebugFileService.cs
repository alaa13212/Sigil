using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;

namespace Sigil.Server.Client.Services;

public class ApiDebugFileService(HttpClient http) : IDebugFileService
{
    public async Task<DebugFileList> ListAsync(int projectId, int page, int pageSize) =>
        (await http.GetFromJsonAsync<DebugFileList>($"api/projects/{projectId}/debug-files?page={page}&pageSize={pageSize}"))!;

    public async Task<bool> DeleteAsync(int projectId, long id) =>
        (await http.DeleteAsync($"api/projects/{projectId}/debug-files/{id}")).IsSuccessStatusCode;
}
