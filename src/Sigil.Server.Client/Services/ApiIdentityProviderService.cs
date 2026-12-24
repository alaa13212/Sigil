using System.Net;
using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;

namespace Sigil.Server.Client.Services;

public class ApiIdentityProviderService(HttpClient http) : IIdentityProviderService
{
    public async Task<List<IdentityProviderConnectionResponse>> GetConnectionsAsync() =>
        await http.GetFromJsonAsync<List<IdentityProviderConnectionResponse>>("api/identity-providers") ?? [];

    public async Task<List<IdentityProviderLoginOptionResponse>> GetEnabledConnectionsAsync() =>
        await http.GetFromJsonAsync<List<IdentityProviderLoginOptionResponse>>("api/identity-providers/available") ?? [];

    public async Task<ServiceProviderEndpointsResponse> GetEndpointsAsync() =>
        await http.GetFromJsonAsync<ServiceProviderEndpointsResponse>("api/identity-providers/endpoints")
        ?? new ServiceProviderEndpointsResponse(IdentityProviderDefaults.DefaultEntityId, IdentityProviderDefaults.SamlModulePath, IdentityProviderDefaults.SamlModulePath + "/Acs", IdentityProviderDefaults.OidcCallbackPath);

    public async Task<IdentityProviderConnectionResponse?> GetConnectionAsync(Guid id)
    {
        var connections = await GetConnectionsAsync();
        return connections.Find(c => c.Id == id);
    }

    public async Task<IdentityProviderConnectionResponse> CreateConnectionAsync(IdentityProviderConnectionRequest request)
    {
        var response = await http.PostAsJsonAsync("api/identity-providers", request);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<IdentityProviderConnectionResponse>())!;
    }

    public async Task<IdentityProviderConnectionResponse?> UpdateConnectionAsync(Guid id, IdentityProviderConnectionRequest request)
    {
        var response = await http.PutAsJsonAsync($"api/identity-providers/{id}", request);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<IdentityProviderConnectionResponse>();
    }

    public async Task<bool> DeleteConnectionAsync(Guid id)
    {
        var response = await http.DeleteAsync($"api/identity-providers/{id}");
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> SetRefreshStateAsync(Guid id, string? metadataXml, DateTime? refreshedAt, string? error) =>
        false;

    public async Task<bool> RefreshAsync(Guid id)
    {
        var response = await http.PostAsync($"api/identity-providers/{id}/refresh", null);
        return response.IsSuccessStatusCode;
    }

    public async Task<List<PendingIdentityProviderUserResponse>> GetPendingUsersAsync() =>
        await http.GetFromJsonAsync<List<PendingIdentityProviderUserResponse>>("api/identity-provider-users/pending") ?? [];

    public async Task<bool> ApproveUserAsync(Guid userId)
    {
        var response = await http.PostAsync($"api/identity-provider-users/{userId}/approve", null);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> RejectUserAsync(Guid userId)
    {
        var response = await http.PostAsync($"api/identity-provider-users/{userId}/reject", null);
        return response.IsSuccessStatusCode;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            ErrorResponse? body = null;
            try
            {
                body = await response.Content.ReadFromJsonAsync<ErrorResponse>();
            }
            catch (System.Text.Json.JsonException)
            {
            }

            if (!string.IsNullOrEmpty(body?.Error)) throw new InvalidOperationException(body.Error);
        }

        response.EnsureSuccessStatusCode();
    }

    private sealed record ErrorResponse(string? Error);
}
