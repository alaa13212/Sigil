using Sigil.Application.Models.IdentityProvider;

namespace Sigil.Application.Interfaces;

public interface IIdentityProviderLoginService
{
    Task<IdentityProviderLoginResult> CompleteLoginAsync(Guid connectionId, IdentityAssertion assertion);

    Task ReconcileConnectionAsync(Guid connectionId);

    Task RevokeConnectionAsync(Guid connectionId);
}
