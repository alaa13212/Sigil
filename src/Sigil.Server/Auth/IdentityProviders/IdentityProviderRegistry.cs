using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Enums;
using Sigil.Server.Auth.Oidc;
using Sigil.Server.Auth.Saml;
using Sustainsys.Saml2.Metadata;

namespace Sigil.Server.Auth.IdentityProviders;

public sealed record SamlConnectionDescriptor(Guid Id, string EntityId, EntityDescriptor Metadata);

public sealed record OidcConnectionDescriptor(
    Guid Id,
    string Issuer,
    string ClientId,
    string? ClientSecret,
    IReadOnlyList<string> Scopes,
    string EmailClaimType,
    string NameClaimType,
    string GroupsClaimType);

public sealed record IdentityProviderSnapshot(
    IReadOnlyList<SamlConnectionDescriptor> SamlConnections,
    IReadOnlyList<OidcConnectionDescriptor> OidcConnections)
{
    public static IdentityProviderSnapshot Empty { get; } = new([], []);
}

public sealed class IdentityProviderRegistry(
    IServiceScopeFactory scopeFactory,
    Saml2OptionsCache samlOptionsCache,
    OidcSchemeManager oidcSchemeManager,
    ILogger<IdentityProviderRegistry> logger) : IAsyncStartupInitializer
{
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private IdentityProviderSnapshot snapshot = IdentityProviderSnapshot.Empty;

    public IdentityProviderSnapshot Current => Volatile.Read(ref snapshot);

    public async Task InitializeAsync()
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            // The tables are missing until a pending migration is applied from within the app, so this
            // must not stop the startup. The registry is initialized again after migrating.
            logger.LogWarning(ex, "The identity providers could not be loaded.");
        }
    }

    public async Task RefreshAsync()
    {
        await refreshLock.WaitAsync();

        try
        {
            await LoadAsync();
        }
        finally
        {
            refreshLock.Release();
        }
    }

    private async Task LoadAsync()
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        var configurationService = scope.ServiceProvider.GetRequiredService<IIdentityProviderRuntimeConfigurationService>();
        var connectionService = scope.ServiceProvider.GetRequiredService<IIdentityProviderService>();

        var configs = await configurationService.GetRuntimeConfigurationsAsync();
        var samlConnections = new List<SamlConnectionDescriptor>();
        var oidcConnections = new List<OidcConnectionDescriptor>();

        foreach (var config in configs)
        {
            if (config.ProviderType == IdentityProviderType.Oidc)
            {
                // The options of every registered scheme are built on each request, so an invalid
                // connection must never be registered.
                if (!OidcSchemes.IsValidIssuer(config.Issuer) || string.IsNullOrWhiteSpace(config.ClientId))
                {
                    logger.LogWarning("The OpenID Connect connection {Id} has no https issuer or no client id and was skipped.", config.Id);
                    continue;
                }

                oidcConnections.Add(new OidcConnectionDescriptor(
                    config.Id,
                    config.Issuer,
                    config.ClientId,
                    config.ClientSecret,
                    OidcSchemes.ParseScopes(config.Scopes),
                    config.EmailClaimType,
                    config.NameClaimType,
                    config.GroupsClaimType));

                continue;
            }

            if (string.IsNullOrWhiteSpace(config.MetadataXml) || string.IsNullOrWhiteSpace(config.EntityId))
            {
                logger.LogWarning("SAML connection {Id} has no metadata or entity id and was skipped.", config.Id);
                continue;
            }

            try
            {
                var metadata = SamlMetadataReader.Read(config.MetadataXml, config.EntityId);
                samlConnections.Add(new SamlConnectionDescriptor(config.Id, config.EntityId, metadata));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The metadata for SAML connection {EntityId} could not be read.", config.EntityId);

                await connectionService.SetRefreshStateAsync(config.Id, null, null, ex.Message);
            }
        }

        Volatile.Write(ref snapshot, new IdentityProviderSnapshot(samlConnections, oidcConnections));

        samlOptionsCache.Invalidate();
        oidcSchemeManager.Apply(oidcConnections);
    }
}
