using Sigil.Application.Models.IdentityProvider;

namespace Sigil.Application.Interfaces;

public interface IIdentityProviderRuntimeConfigurationService
{
    Task<List<IdentityProviderConnectionRuntimeConfig>> GetRuntimeConfigurationsAsync();
}
