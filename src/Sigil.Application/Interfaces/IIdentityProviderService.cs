using Sigil.Application.Models.IdentityProvider;

namespace Sigil.Application.Interfaces;

public interface IIdentityProviderService
{
    Task<List<IdentityProviderConnectionResponse>> GetConnectionsAsync();
    Task<List<IdentityProviderLoginOptionResponse>> GetEnabledConnectionsAsync();
    Task<ServiceProviderEndpointsResponse> GetEndpointsAsync();
    Task<IdentityProviderConnectionResponse?> GetConnectionAsync(Guid id);
    Task<IdentityProviderConnectionResponse> CreateConnectionAsync(IdentityProviderConnectionRequest request);
    Task<IdentityProviderConnectionResponse?> UpdateConnectionAsync(Guid id, IdentityProviderConnectionRequest request);
    Task<bool> DeleteConnectionAsync(Guid id);
    Task<bool> SetRefreshStateAsync(Guid id, string? metadataXml, DateTime? refreshedAt, string? error);
    Task<bool> RefreshAsync(Guid id);
    Task<List<PendingIdentityProviderUserResponse>> GetPendingUsersAsync();
    Task<bool> ApproveUserAsync(Guid userId);
    Task<bool> RejectUserAsync(Guid userId);
}
