using System.ComponentModel.DataAnnotations;
using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

public class IdentityProviderConnection
{
    public Guid Id { get; set; }

    [Required, MaxLength(200)]
    public required string Name { get; set; }

    [MaxLength(200)]
    public string? DisplayName { get; set; }

    public IdentityProviderType ProviderType { get; set; } = IdentityProviderType.Saml;

    [MaxLength(500)]
    public string? EntityId { get; set; }

    [MaxLength(1000)]
    public string? MetadataUrl { get; set; }

    public string? MetadataXml { get; set; }

    [MaxLength(500)]
    public string? Issuer { get; set; }

    [MaxLength(500)]
    public string? ClientId { get; set; }

    public string? EncryptedClientSecret { get; set; }

    [MaxLength(500)]
    public string? Scopes { get; set; }

    public DateTime? RefreshedAt { get; set; }

    [MaxLength(1000)]
    public string? RefreshError { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>People signing in through a trusted connection get access without administrator approval.</summary>
    public bool IsTrusted { get; set; }

    [MaxLength(200)]
    public string EmailClaimType { get; set; } = "email";

    [MaxLength(200)]
    public string NameClaimType { get; set; } = "name";

    [MaxLength(200)]
    public string GroupsClaimType { get; set; } = "groups";

    [MaxLength(200)]
    public string? DefaultTeamName { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public ICollection<IdentityProviderGroupMapping> GroupMappings { get; set; } = [];

    public ICollection<IdentityProviderLink> Links { get; set; } = [];
}
