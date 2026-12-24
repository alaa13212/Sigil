using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Interfaces;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Persistence;

internal class IdentityProviderService(
    SigilDbContext dbContext,
    IDateTime dateTime,
    IAppConfigService configService,
    IHttpClientFactory httpClientFactory,
    TokenEncryptionService tokenEncryption,
    IIdentityProviderLoginService loginService)
    : IIdentityProviderService, IIdentityProviderRuntimeConfigurationService
{
    public Task<ServiceProviderEndpointsResponse> GetEndpointsAsync()
    {
        var hostUrl = configService.HostUrl?.TrimEnd('/');
        var origin = string.IsNullOrWhiteSpace(hostUrl) ? null : hostUrl;

        return Task.FromResult(new ServiceProviderEndpointsResponse(
            origin is null ? IdentityProviderDefaults.DefaultEntityId : origin + IdentityProviderDefaults.SamlModulePath,
            origin + IdentityProviderDefaults.SamlModulePath,
            origin + IdentityProviderDefaults.SamlModulePath + "/Acs",
            origin + IdentityProviderDefaults.OidcCallbackPath));
    }

    public async Task<List<IdentityProviderConnectionResponse>> GetConnectionsAsync()
    {
        var connections = await dbContext.IdentityProviderConnections
            .Include(c => c.GroupMappings)
            .OrderBy(c => c.Name)
            .ToListAsync();

        return connections.Select(ToResponse).ToList();
    }

    public async Task<List<IdentityProviderLoginOptionResponse>> GetEnabledConnectionsAsync()
    {
        return await dbContext.IdentityProviderConnections
            .Where(c => c.IsEnabled)
            .OrderBy(c => c.Name)
            .Select(c => new IdentityProviderLoginOptionResponse(c.Id, c.Name, c.DisplayName, c.ProviderType))
            .ToListAsync();
    }

    public async Task<List<IdentityProviderConnectionRuntimeConfig>> GetRuntimeConfigurationsAsync()
    {
        var connections = await dbContext.IdentityProviderConnections
            .Where(c => c.IsEnabled)
            .OrderBy(c => c.Name)
            .ToListAsync();

        return connections.Select(c => new IdentityProviderConnectionRuntimeConfig(
            c.Id,
            c.ProviderType,
            c.EntityId,
            c.MetadataXml,
            c.Issuer,
            c.ClientId,
            DecryptSecret(c.EncryptedClientSecret),
            c.Scopes,
            c.EmailClaimType,
            c.NameClaimType,
            c.GroupsClaimType)).ToList();
    }

    public async Task<IdentityProviderConnectionResponse?> GetConnectionAsync(Guid id)
    {
        var connection = await dbContext.IdentityProviderConnections
            .Include(c => c.GroupMappings)
            .FirstOrDefaultAsync(c => c.Id == id);

        return connection is null ? null : ToResponse(connection);
    }

    public async Task<IdentityProviderConnectionResponse> CreateConnectionAsync(IdentityProviderConnectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var connection = new IdentityProviderConnection
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            DisplayName = Trim(request.DisplayName),
            ProviderType = request.ProviderType,
            EntityId = request.ProviderType == IdentityProviderType.Saml ? Trim(request.EntityId) : null,
            MetadataUrl = request.ProviderType == IdentityProviderType.Saml ? Trim(request.MetadataUrl) : null,
            Issuer = request.ProviderType == IdentityProviderType.Oidc ? Trim(request.Issuer) : null,
            ClientId = request.ProviderType == IdentityProviderType.Oidc ? Trim(request.ClientId) : null,
            EncryptedClientSecret = request.ProviderType == IdentityProviderType.Oidc
                ? EncryptSecret(request.ClientSecret)
                : null,
            Scopes = request.ProviderType == IdentityProviderType.Oidc
                ? Trim(request.Scopes) ?? IdentityProviderDefaults.DefaultOidcScopes
                : null,
            IsEnabled = request.IsEnabled,
            IsTrusted = request.IsTrusted,
            EmailClaimType = Normalize(request.EmailClaimType, "email"),
            NameClaimType = Normalize(request.NameClaimType, "name"),
            GroupsClaimType = Normalize(request.GroupsClaimType, "groups"),
            DefaultTeamName = Trim(request.DefaultTeamName),
            CreatedAt = dateTime.UtcNow,
            UpdatedAt = dateTime.UtcNow
        };

        AddGroupMappings(connection, request.GroupMappings);

        dbContext.IdentityProviderConnections.Add(connection);
        await dbContext.SaveChangesAsync();

        return ToResponse(connection);
    }

    public async Task<IdentityProviderConnectionResponse?> UpdateConnectionAsync(Guid id, IdentityProviderConnectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var connection = await dbContext.IdentityProviderConnections
            .AsTracking()
            .Include(c => c.GroupMappings)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (connection is null) return null;

        connection.Name = request.Name.Trim();
        connection.DisplayName = Trim(request.DisplayName);
        connection.ProviderType = request.ProviderType;
        connection.EntityId = request.ProviderType == IdentityProviderType.Saml ? Trim(request.EntityId) : null;
        connection.MetadataUrl = request.ProviderType == IdentityProviderType.Saml ? Trim(request.MetadataUrl) : null;
        connection.Issuer = request.ProviderType == IdentityProviderType.Oidc ? Trim(request.Issuer) : null;
        connection.ClientId = request.ProviderType == IdentityProviderType.Oidc ? Trim(request.ClientId) : null;
        connection.Scopes = request.ProviderType == IdentityProviderType.Oidc
            ? Trim(request.Scopes) ?? IdentityProviderDefaults.DefaultOidcScopes
            : null;

        if (request.ProviderType == IdentityProviderType.Oidc && !string.IsNullOrWhiteSpace(request.ClientSecret))
            connection.EncryptedClientSecret = EncryptSecret(request.ClientSecret);

        connection.IsEnabled = request.IsEnabled;
        connection.IsTrusted = request.IsTrusted;
        connection.EmailClaimType = Normalize(request.EmailClaimType, "email");
        connection.NameClaimType = Normalize(request.NameClaimType, "name");
        connection.GroupsClaimType = Normalize(request.GroupsClaimType, "groups");
        connection.DefaultTeamName = Trim(request.DefaultTeamName);
        connection.UpdatedAt = dateTime.UtcNow;

        connection.GroupMappings.Clear();
        AddGroupMappings(connection, request.GroupMappings);

        await dbContext.SaveChangesAsync();

        await loginService.ReconcileConnectionAsync(id);

        return ToResponse(connection);
    }

    public async Task<bool> DeleteConnectionAsync(Guid id)
    {
        var connection = await dbContext.IdentityProviderConnections
            .AsTracking()
            .FirstOrDefaultAsync(c => c.Id == id);

        if (connection is null) return false;

        await loginService.RevokeConnectionAsync(id);

        dbContext.IdentityProviderConnections.Remove(connection);
        await dbContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> SetRefreshStateAsync(Guid id, string? metadataXml, DateTime? refreshedAt, string? error)
    {
        var connection = await dbContext.IdentityProviderConnections
            .AsTracking()
            .FirstOrDefaultAsync(c => c.Id == id);

        if (connection is null) return false;

        if (metadataXml is not null)
            connection.MetadataXml = metadataXml;

        if (error is not null)
            connection.RefreshError = error.Length > 1000 ? error[..1000] : error;
        else
        {
            connection.RefreshedAt = refreshedAt ?? connection.RefreshedAt;
            connection.RefreshError = null;
        }

        connection.UpdatedAt = dateTime.UtcNow;

        await dbContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> RefreshAsync(Guid id)
    {
        var connection = await GetConnectionAsync(id);
        if (connection is null) return false;

        return connection.ProviderType switch
        {
            IdentityProviderType.Saml => await RefreshSamlAsync(connection),
            IdentityProviderType.Oidc => await RefreshOidcAsync(connection),
            _ => false
        };
    }

    public async Task<List<PendingIdentityProviderUserResponse>> GetPendingUsersAsync()
    {
        return await dbContext.Users
            .Where(u => u.IdentityProviderLink!.Status == IdentityProviderUserStatus.Pending)
            .OrderBy(u => u.CreatedAt)
            .Select(u => new PendingIdentityProviderUserResponse(
                u.Id,
                u.Email ?? "",
                u.DisplayName,
                u.IdentityProviderLink!.Connection != null ? u.IdentityProviderLink.Connection.Name : null,
                u.CreatedAt,
                u.PasswordHash != null
                    || u.LastLogin != null
                    || u.Passkeys.Any()
                    || u.TeamMemberships.Any()
                    || dbContext.UserRoles.Any(r => r.UserId == u.Id)))
            .ToListAsync();
    }

    public async Task<bool> ApproveUserAsync(Guid userId)
    {
        return await SetUserStatusAsync(userId, IdentityProviderUserStatus.Approved);
    }

    public async Task<bool> RejectUserAsync(Guid userId)
    {
        return await SetUserStatusAsync(userId, IdentityProviderUserStatus.Rejected);
    }

    private async Task<bool> RefreshSamlAsync(IdentityProviderConnectionResponse connection)
    {
        if (string.IsNullOrWhiteSpace(connection.MetadataUrl)) return false;

        try
        {
            var client = httpClientFactory.CreateClient(IdentityProviderDocumentDownloader.ClientName);
            var xml = await IdentityProviderDocumentDownloader.DownloadAsync(client, connection.MetadataUrl);

            await SetRefreshStateAsync(connection.Id, xml, dateTime.UtcNow, null);
            return true;
        }
        catch (Exception ex)
        {
            await SetRefreshStateAsync(connection.Id, null, null, ex.Message);
            return false;
        }
    }

    private async Task<bool> RefreshOidcAsync(IdentityProviderConnectionResponse connection)
    {
        if (string.IsNullOrWhiteSpace(connection.Issuer)) return false;

        try
        {
            var client = httpClientFactory.CreateClient(IdentityProviderDocumentDownloader.ClientName);
            var document = await IdentityProviderDocumentDownloader.DownloadAsync(client, DiscoveryUrl(connection.Issuer!));

            var issuer = ReadIssuer(document);
            if (!string.Equals(issuer?.TrimEnd('/'), connection.Issuer!.TrimEnd('/'), StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"The discovery document describes '{issuer}' but the connection is configured for '{connection.Issuer}'.");

            await SetRefreshStateAsync(connection.Id, null, dateTime.UtcNow, null);
            return true;
        }
        catch (Exception ex)
        {
            await SetRefreshStateAsync(connection.Id, null, null, ex.Message);
            return false;
        }
    }

    private async Task<bool> SetUserStatusAsync(Guid userId, IdentityProviderUserStatus status)
    {
        var link = await dbContext.IdentityProviderLinks
            .AsTracking()
            .FirstOrDefaultAsync(l => l.UserId == userId);

        if (link is null) return false;

        link.Status = status;
        await dbContext.SaveChangesAsync();
        return true;
    }

    private static void AddGroupMappings(IdentityProviderConnection connection, List<IdentityProviderGroupMappingRequest>? mappings)
    {
        if (mappings is null) return;

        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.GroupName)) continue;

            connection.GroupMappings.Add(new IdentityProviderGroupMapping
            {
                GroupName = mapping.GroupName.Trim(),
                TeamName = string.IsNullOrWhiteSpace(mapping.TeamName) ? null : mapping.TeamName.Trim(),
                Role = mapping.Role,
                GrantsGlobalAdmin = mapping.GrantsGlobalAdmin
            });
        }
    }

    private static string Normalize(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string? Trim(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string DiscoveryUrl(string issuer) =>
        issuer.TrimEnd('/') + "/.well-known/openid-configuration";

    private static string? ReadIssuer(string document)
    {
        try
        {
            using var parsed = JsonDocument.Parse(document);
            return parsed.RootElement.TryGetProperty("issuer", out var issuer) ? issuer.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string? EncryptSecret(string? secret) =>
        string.IsNullOrWhiteSpace(secret) ? null : tokenEncryption.EncryptClientSecret(secret);

    private string? DecryptSecret(string? encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted)) return null;

        try
        {
            return tokenEncryption.DecryptClientSecret(encrypted);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IdentityProviderConnectionResponse ToResponse(IdentityProviderConnection connection) =>
        new(
            connection.Id,
            connection.Name,
            connection.ProviderType,
            connection.DisplayName,
            connection.EntityId,
            connection.MetadataUrl,
            connection.Issuer,
            connection.ClientId,
            !string.IsNullOrWhiteSpace(connection.EncryptedClientSecret),
            connection.Scopes,
            !string.IsNullOrWhiteSpace(connection.MetadataXml),
            connection.RefreshedAt,
            connection.RefreshError,
            connection.IsEnabled,
            connection.IsTrusted,
            connection.EmailClaimType,
            connection.NameClaimType,
            connection.GroupsClaimType,
            connection.DefaultTeamName,
            connection.GroupMappings
                .OrderBy(m => m.GroupName)
                .Select(m => new IdentityProviderGroupMappingResponse(m.Id, m.GroupName, m.TeamName, m.Role, m.GrantsGlobalAdmin))
                .ToList(),
            connection.CreatedAt,
            connection.UpdatedAt);
}
