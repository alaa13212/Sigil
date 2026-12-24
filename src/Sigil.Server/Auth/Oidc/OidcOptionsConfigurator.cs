using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Server.Auth.IdentityProviders;

namespace Sigil.Server.Auth.Oidc;

internal sealed class OidcOptionsConfigurator(
    IdentityProviderRegistry registry,
    IAppConfigService configService,
    IHttpClientFactory httpClientFactory,
    ILogger<OidcOptionsConfigurator> logger) : IConfigureNamedOptions<OpenIdConnectOptions>
{
    private static readonly string[] FallbackClaims =
        ["email", "email_verified", "name", "preferred_username", "groups", "roles", "group"];

    public void Configure(OpenIdConnectOptions options) => Configure(null, options);

    public void Configure(string? name, OpenIdConnectOptions options)
    {
        if (!OidcSchemes.TryParse(name, out var connectionId)) return;

        options.SignInScheme = IdentityProviderSchemes.External;
        options.CallbackPath = OidcSchemes.CallbackPath(connectionId);
        options.RemoteSignOutPath = default;
        options.SignedOutCallbackPath = default;

        var connection = registry.Current.OidcConnections.FirstOrDefault(c => c.Id == connectionId);
        if (connection is null) return;

        options.Authority = connection.Issuer;
        options.ClientId = connection.ClientId;
        options.ClientSecret = connection.ClientSecret;
        options.Backchannel = httpClientFactory.CreateClient(IdentityProviderDefaults.OidcBackchannelClientName);

        // Code flow with PKCE. The query response mode returns through a top-level GET, so the
        // protocol cookies can be Lax and also work without HTTPS on the Sigil side.
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        options.Scope.Clear();
        foreach (var scope in connection.Scopes) options.Scope.Add(scope);

        options.SaveTokens = false;
        options.MapInboundClaims = false;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.ClaimActions.Clear();

        var claimTypes = FallbackClaims
            .Concat([connection.EmailClaimType, connection.NameClaimType, connection.GroupsClaimType])
            .Distinct(StringComparer.Ordinal);

        foreach (var claimType in claimTypes) options.ClaimActions.MapJsonKey(claimType, claimType);

        options.Events.OnRedirectToIdentityProvider = context =>
        {
            var hostUrl = configService.HostUrl?.TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(hostUrl))
                context.ProtocolMessage.RedirectUri = hostUrl + context.Options.CallbackPath;

            return Task.CompletedTask;
        };

        options.Events.OnRemoteFailure = context =>
        {
            logger.LogWarning(context.Failure, "An OpenID Connect sign-in through connection {Id} failed.", connectionId);
            context.Response.Redirect("/login?error=sso");
            context.HandleResponse();
            return Task.CompletedTask;
        };
    }
}
