using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Sigil.Server.Auth.IdentityProviders;

namespace Sigil.Server.Auth.Oidc;

/// <summary>Keeps one authentication scheme registered per enabled OpenID Connect connection.</summary>
public sealed class OidcSchemeManager(
    IAuthenticationSchemeProvider schemeProvider,
    IOptionsMonitorCache<OpenIdConnectOptions> optionsCache)
{
    private readonly HashSet<string> registered = new(StringComparer.Ordinal);

    // Calls are serialized by IdentityProviderRegistry.
    internal void Apply(IReadOnlyCollection<OidcConnectionDescriptor> connections)
    {
        var desired = connections.Select(c => OidcSchemes.For(c.Id)).ToHashSet(StringComparer.Ordinal);

        foreach (var scheme in registered.Except(desired).ToList())
        {
            schemeProvider.RemoveScheme(scheme);
            registered.Remove(scheme);
        }

        optionsCache.Clear();

        foreach (var scheme in desired.Except(registered).ToList())
        {
            schemeProvider.AddScheme(new AuthenticationScheme(scheme, null, typeof(OpenIdConnectHandler)));
            registered.Add(scheme);
        }
    }
}
