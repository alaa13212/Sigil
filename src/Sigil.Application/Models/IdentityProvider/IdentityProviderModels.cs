using Sigil.Domain.Enums;

namespace Sigil.Application.Models.IdentityProvider;

public record IdentityProviderGroupMappingRequest(
    string GroupName,
    string? TeamName = null,
    TeamRole Role = TeamRole.Member,
    bool GrantsGlobalAdmin = false);

public record IdentityProviderConnectionRequest(
    string Name,
    IdentityProviderType ProviderType = IdentityProviderType.Saml,
    string? DisplayName = null,
    string? EntityId = null,
    string? MetadataUrl = null,
    string? Issuer = null,
    string? ClientId = null,
    string? ClientSecret = null,
    string? Scopes = null,
    bool IsEnabled = true,
    string? EmailClaimType = null,
    string? NameClaimType = null,
    string? GroupsClaimType = null,
    string? DefaultTeamName = null,
    List<IdentityProviderGroupMappingRequest>? GroupMappings = null,
    bool IsTrusted = false);

public record IdentityProviderGroupMappingResponse(
    Guid Id,
    string GroupName,
    string? TeamName,
    TeamRole Role,
    bool GrantsGlobalAdmin);

public record IdentityProviderConnectionResponse(
    Guid Id,
    string Name,
    IdentityProviderType ProviderType,
    string? DisplayName,
    string? EntityId,
    string? MetadataUrl,
    string? Issuer,
    string? ClientId,
    bool HasClientSecret,
    string? Scopes,
    bool HasMetadata,
    DateTime? RefreshedAt,
    string? RefreshError,
    bool IsEnabled,
    bool IsTrusted,
    string EmailClaimType,
    string NameClaimType,
    string GroupsClaimType,
    string? DefaultTeamName,
    List<IdentityProviderGroupMappingResponse> GroupMappings,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record IdentityProviderLoginOptionResponse(
    Guid Id,
    string Name,
    string? DisplayName,
    IdentityProviderType ProviderType);

public record IdentityProviderConnectionRuntimeConfig(
    Guid Id,
    IdentityProviderType ProviderType,
    string? EntityId,
    string? MetadataXml,
    string? Issuer,
    string? ClientId,
    string? ClientSecret,
    string? Scopes,
    string EmailClaimType,
    string NameClaimType,
    string GroupsClaimType);

public record ServiceProviderEndpointsResponse(string EntityId, string MetadataUrl, string AcsUrl, string OidcCallbackBaseUrl);

public static class IdentityProviderDefaults
{
    public const string SamlModulePath = "/saml/sp";
    public const string LoginPath = "/sso/login";
    public const string CompletePath = "/sso/complete";
    public const string OidcCallbackPath = "/oidc/callback";
    public const string DefaultEntityId = "urn:sigil:saml";
    public const string DefaultOidcScopes = "openid profile email";
    public const string OidcBackchannelClientName = "oidc-backchannel";
}

public record PendingIdentityProviderUserResponse(
    Guid UserId,
    string Email,
    string? DisplayName,
    string? ConnectionName,
    DateTime CreatedAt,
    bool IsExistingAccount);

public record IdentityAssertion(IReadOnlyDictionary<string, IReadOnlyList<string>> Claims);

public enum IdentityProviderLoginStatus
{
    Approved,
    Pending,
    Rejected,
    Failed
}

public record IdentityProviderLoginResult(IdentityProviderLoginStatus Status, Guid? UserId, string? Message);
