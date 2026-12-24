using Sigil.Application.Models.IdentityProvider;

namespace Sigil.Server.Auth.Oidc;

internal static class OidcSchemes
{
    private const string Prefix = "oidc-";
    private const string OpenIdScope = "openid";

    public static string For(Guid connectionId) => Prefix + connectionId.ToString("N");

    public static bool TryParse(string? scheme, out Guid connectionId)
    {
        connectionId = Guid.Empty;

        if (scheme is null || !scheme.StartsWith(Prefix, StringComparison.Ordinal)) return false;

        return Guid.TryParseExact(scheme[Prefix.Length..], "N", out connectionId);
    }

    public static string CallbackPath(Guid connectionId) =>
        $"{IdentityProviderDefaults.OidcCallbackPath}/{connectionId:D}";

    public static bool IsValidIssuer(string? issuer) =>
        Uri.TryCreate(issuer, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public static IReadOnlyList<string> ParseScopes(string? scopes)
    {
        var parsed = (string.IsNullOrWhiteSpace(scopes) ? IdentityProviderDefaults.DefaultOidcScopes : scopes)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return parsed.Prepend(OpenIdScope).Distinct(StringComparer.Ordinal).ToList();
    }
}
