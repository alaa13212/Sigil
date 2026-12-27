using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;

namespace Sigil.Server.Client.Services;

public class ApiUploadTokenService(HttpClient http) : IUploadTokenService
{
    public async Task<List<UploadTokenSummary>> ListAsync(int projectId) =>
        await http.GetFromJsonAsync<List<UploadTokenSummary>>($"api/projects/{projectId}/upload-tokens") ?? [];

    public async Task<UploadTokenCreated> CreateAsync(int projectId, string name)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/upload-tokens", new CreateUploadTokenRequest(name));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UploadTokenCreated>())!;
    }

    public async Task<bool> DeleteAsync(int projectId, int tokenId) =>
        (await http.DeleteAsync($"api/projects/{projectId}/upload-tokens/{tokenId}")).IsSuccessStatusCode;
}
