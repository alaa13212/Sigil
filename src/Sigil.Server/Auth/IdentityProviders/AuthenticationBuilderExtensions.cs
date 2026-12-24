using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Server.Auth.Oidc;
using Sigil.Server.Auth.Saml;
using Sustainsys.Saml2.AspNetCore2;

namespace Sigil.Server.Auth.IdentityProviders;

public static class AuthenticationBuilderExtensions
{
    /// <summary>Adds sign-in through the SAML and OpenID Connect connections configured at runtime.</summary>
    public static AuthenticationBuilder AddExternalIdentityProviders(this AuthenticationBuilder builder)
    {
        var services = builder.Services;

        services.AddSingleton<IdentityProviderRegistry>();
        services.AddSingleton<IAsyncStartupInitializer>(sp => sp.GetRequiredService<IdentityProviderRegistry>());
        services.AddHostedService<IdentityProviderRefreshWorker>();

        services.AddSingleton<Saml2OptionsCache>();
        services.Replace(ServiceDescriptor.Singleton<IOptionsMonitorCache<Saml2Options>>(
            sp => sp.GetRequiredService<Saml2OptionsCache>()));
        services.AddSingleton<IConfigureOptions<Saml2Options>, SamlOptionsConfigurator>();

        // The schemes themselves are added per connection by OidcSchemeManager.
        services.AddTransient<OpenIdConnectHandler>();
        services.AddSingleton<OidcSchemeManager>();
        services.AddSingleton<IConfigureOptions<OpenIdConnectOptions>, OidcOptionsConfigurator>();
        services.AddSingleton<IPostConfigureOptions<OpenIdConnectOptions>, OpenIdConnectPostConfigureOptions>();

        return builder
            .AddCookie(IdentityProviderSchemes.External, options =>
            {
                options.Cookie.Name = "Sigil.External";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.IsEssential = true;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                options.SlidingExpiration = false;
            })
            .AddSaml2(SamlConstants.Scheme, _ => { });
    }
}
