using System.Net;
using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;

namespace Sigil.Server.Client.Services;

public class ApiCliLoginApprovalService(HttpClient http) : ICliLoginApprovalService
{
    public async Task<PendingCliLogin?> FindAsync(string userCode)
    {
        var response = await http.GetAsync($"api/cli-login/{Uri.EscapeDataString(userCode)}");
        if (response.StatusCode == HttpStatusCode.NotFound) return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PendingCliLogin>();
    }

    public async Task<bool> DecideAsync(Guid userId, string userCode, bool approve)
    {
        var response = await http.PostAsJsonAsync("api/cli-login/decision", new DecideCliLoginRequest(userCode, approve));
        if (response.StatusCode == HttpStatusCode.NotFound) return false;

        response.EnsureSuccessStatusCode();
        return true;
    }
}
