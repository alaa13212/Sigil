using Sigil.Application.Models.IdentityProvider;

namespace Sigil.Server.Auth.Saml;

public static class SamlConstants
{
    public const string Scheme = "Saml2";
    public const string ModulePath = IdentityProviderDefaults.SamlModulePath;
    public const string DefaultEntityId = IdentityProviderDefaults.DefaultEntityId;
}
