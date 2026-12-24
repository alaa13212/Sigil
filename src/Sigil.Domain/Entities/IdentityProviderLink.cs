using System.ComponentModel.DataAnnotations;
using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

/// <summary>
/// Ties a user to the external identity they sign in with. Kept out of <see cref="User"/> so that
/// administrators can still sign in, and apply it, while the migration adding this table is pending.
/// </summary>
public class IdentityProviderLink
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid? ConnectionId { get; set; }
    public IdentityProviderConnection? Connection { get; set; }

    public IdentityProviderUserStatus Status { get; set; }

    /// <summary>The SAML name id or the OpenID Connect subject.</summary>
    [MaxLength(500)]
    public string? Subject { get; set; }

    /// <summary>The connection that granted the global admin role, if any.</summary>
    public Guid? AdminConnectionId { get; set; }

    public string? Groups { get; set; }
}
