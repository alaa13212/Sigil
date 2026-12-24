using Microsoft.AspNetCore.DataProtection;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class IdentityProviderServiceTests(TestDatabaseFixture fixture)
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private IServiceProvider BuildProvider(Func<HttpRequestMessage, HttpResponseMessage>? responder = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SigilDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddHttpClient();
        services.AddIdentity<User, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
            })
            .AddEntityFrameworkStores<SigilDbContext>()
            .AddDefaultTokenProviders();

        if (responder is not null)
        {
            services.AddHttpClient(IdentityProviderDocumentDownloader.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(responder));
        }

        return services.BuildServiceProvider();
    }

    private IdentityProviderService CreateService(Func<HttpRequestMessage, HttpResponseMessage>? responder = null)
    {
        var provider = BuildProvider(responder);
        var ctx = provider.GetRequiredService<SigilDbContext>();

        var loginService = new IdentityProviderLoginService(
            ctx,
            provider.GetRequiredService<UserManager<User>>(),
            provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
            new DateTimeProvider());

        return new IdentityProviderService(
            ctx,
            new DateTimeProvider(),
            Substitute.For<IAppConfigService>(),
            provider.GetRequiredService<IHttpClientFactory>(),
            new TokenEncryptionService(new EphemeralDataProtectionProvider()),
            loginService);
    }

    private static IdentityProviderConnectionRequest CreateRequest(string name) => new(
        name,
        IdentityProviderType.Saml,
        $"{name} display",
        $"https://idp.example.com/{name}/metadata",
        $"https://idp.example.com/{name}/metadata");

    [Fact]
    public async Task CreateConnectionAsync_PersistsConnectionWithMappings()
    {
        var service = CreateService();
        var name = $"saml_{Guid.NewGuid():N}";

        var request = CreateRequest(name) with
        {
            GroupMappings =
            [
                new IdentityProviderGroupMappingRequest("engineering", "Engineering", TeamRole.Admin, true)
            ]
        };

        var created = await service.CreateConnectionAsync(request);

        created.Name.Should().Be(name);
        created.EntityId.Should().Be(request.EntityId);
        created.GroupMappings.Should().ContainSingle();
        created.GroupMappings[0].GroupName.Should().Be("engineering");
        created.GroupMappings[0].Role.Should().Be(TeamRole.Admin);
        created.GroupMappings[0].GrantsGlobalAdmin.Should().BeTrue();

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task UpdateConnectionAsync_ReplacesGroupMappings()
    {
        var service = CreateService();
        var name = $"saml_{Guid.NewGuid():N}";

        var created = await service.CreateConnectionAsync(CreateRequest(name) with
        {
            GroupMappings = [new IdentityProviderGroupMappingRequest("old", "Old")]
        });

        var updated = await service.UpdateConnectionAsync(created.Id, CreateRequest(name) with
        {
            GroupMappings = [new IdentityProviderGroupMappingRequest("new", "New", TeamRole.Owner)]
        });

        updated.Should().NotBeNull();
        updated!.GroupMappings.Should().ContainSingle();
        updated.GroupMappings[0].GroupName.Should().Be("new");
        updated.GroupMappings[0].Role.Should().Be(TeamRole.Owner);

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task IsTrusted_IsOffByDefaultAndCanBeChanged()
    {
        var service = CreateService();
        var request = CreateRequest($"saml_{Guid.NewGuid():N}");

        var created = await service.CreateConnectionAsync(request);
        created.IsTrusted.Should().BeFalse();

        await service.UpdateConnectionAsync(created.Id, request with { IsTrusted = true });
        (await service.GetConnectionAsync(created.Id))!.IsTrusted.Should().BeTrue();

        await service.UpdateConnectionAsync(created.Id, request with { IsTrusted = false });
        (await service.GetConnectionAsync(created.Id))!.IsTrusted.Should().BeFalse();

        await service.DeleteConnectionAsync(created.Id);
    }

    private static IdentityProviderConnectionRequest CreateOidcRequest(string? secret, string issuer = "https://93.184.216.34") => new(
        $"oidc_{Guid.NewGuid():N}",
        IdentityProviderType.Oidc,
        EntityId: "ignored",
        Issuer: issuer,
        ClientId: "sigil",
        ClientSecret: secret);

    [Fact]
    public async Task OidcConnection_KeepsSecretEncryptedAndOnlyReplacesItWhenGiven()
    {
        var service = CreateService();
        var created = await service.CreateConnectionAsync(CreateOidcRequest("s3cret"));

        created.HasClientSecret.Should().BeTrue();
        created.EntityId.Should().BeNull();
        created.Scopes.Should().Be("openid profile email");

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<SigilDbContext>()
                .IdentityProviderConnections.FirstAsync(c => c.Id == created.Id);
            stored.EncryptedClientSecret.Should().NotContain("s3cret");
        }

        await service.UpdateConnectionAsync(created.Id, CreateOidcRequest(null));
        (await service.GetRuntimeConfigurationsAsync()).Single(c => c.Id == created.Id).ClientSecret.Should().Be("s3cret");

        await service.UpdateConnectionAsync(created.Id, CreateOidcRequest("rotated"));
        (await service.GetRuntimeConfigurationsAsync()).Single(c => c.Id == created.Id).ClientSecret.Should().Be("rotated");

        await service.DeleteConnectionAsync(created.Id);
    }

    [Theory]
    [InlineData("https://93.184.216.34/", true)]
    [InlineData("https://other.example.com", false)]
    public async Task RefreshAsync_Oidc_RequiresTheConfiguredIssuer(string documentIssuer, bool expected)
    {
        Uri? requested = null;
        var service = CreateService(request =>
        {
            requested = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"issuer":"{{documentIssuer}}"}""") };
        });
        var created = await service.CreateConnectionAsync(CreateOidcRequest(null));

        (await service.RefreshAsync(created.Id)).Should().Be(expected);

        requested!.AbsolutePath.Should().Be("/.well-known/openid-configuration");
        var reloaded = await service.GetConnectionAsync(created.Id);
        (reloaded!.RefreshError is null).Should().Be(expected);

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task DeleteConnectionAsync_RemovesConnection()
    {
        var service = CreateService();
        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}"));

        (await service.DeleteConnectionAsync(created.Id)).Should().BeTrue();
        (await service.DeleteConnectionAsync(created.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task SetRefreshStateAsync_WithXml_StoresMetadata()
    {
        var service = CreateService();
        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}"));

        var fetchedAt = DateTime.UtcNow;
        (await service.SetRefreshStateAsync(created.Id, "<EntityDescriptor />", fetchedAt, null)).Should().BeTrue();

        var reloaded = await service.GetConnectionAsync(created.Id);
        reloaded.Should().NotBeNull();
        reloaded!.HasMetadata.Should().BeTrue();
        reloaded.RefreshedAt.Should().Be(fetchedAt);
        reloaded.RefreshError.Should().BeNull();

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task SetRefreshStateAsync_WithError_KeepsExistingMetadata()
    {
        var service = CreateService();
        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}"));

        await service.SetRefreshStateAsync(created.Id, "<EntityDescriptor />", DateTime.UtcNow, null);
        await service.SetRefreshStateAsync(created.Id, null, null, "boom");

        var reloaded = await service.GetConnectionAsync(created.Id);
        reloaded.Should().NotBeNull();
        reloaded!.HasMetadata.Should().BeTrue();
        reloaded.RefreshError.Should().Be("boom");

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task GetEnabledConnectionsAsync_ExcludesDisabledConnections()
    {
        var service = CreateService();
        var enabled = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}"));
        var disabled = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}") with { IsEnabled = false });

        var available = await service.GetEnabledConnectionsAsync();

        available.Should().Contain(c => c.Id == enabled.Id);
        available.Should().NotContain(c => c.Id == disabled.Id);

        await service.DeleteConnectionAsync(enabled.Id);
        await service.DeleteConnectionAsync(disabled.Id);
    }

    [Fact]
    public async Task GetRuntimeConfigurationsAsync_ReturnsEnabledConnectionsWithMetadata()
    {
        var service = CreateService();
        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}"));
        await service.SetRefreshStateAsync(created.Id, "<EntityDescriptor />", DateTime.UtcNow, null);

        var configs = await service.GetRuntimeConfigurationsAsync();

        configs.Should().ContainSingle(c => c.Id == created.Id);
        configs.First(c => c.Id == created.Id).MetadataXml.Should().Be("<EntityDescriptor />");

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task GetEndpointsAsync_UsesConfiguredHostUrl()
    {
        var provider = BuildProvider();
        var configService = Substitute.For<IAppConfigService>();
        configService.HostUrl.Returns("https://sigil.example.com/");

        var service = new IdentityProviderService(
            provider.GetRequiredService<SigilDbContext>(),
            new DateTimeProvider(),
            configService,
            provider.GetRequiredService<IHttpClientFactory>(),
            new TokenEncryptionService(new EphemeralDataProtectionProvider()),
            new IdentityProviderLoginService(
                provider.GetRequiredService<SigilDbContext>(),
                provider.GetRequiredService<UserManager<User>>(),
                provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
                new DateTimeProvider()));

        var endpoints = await service.GetEndpointsAsync();

        endpoints.EntityId.Should().Be("https://sigil.example.com/saml/sp");
        endpoints.MetadataUrl.Should().Be("https://sigil.example.com/saml/sp");
        endpoints.AcsUrl.Should().Be("https://sigil.example.com/saml/sp/Acs");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("hash", true)]
    public async Task GetPendingUsersAsync_FlagsAccountsThatExistedBefore(string? passwordHash, bool expected)
    {
        var service = CreateService();
        var email = $"pending_{Guid.NewGuid():N}@example.com";
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            PasswordHash = passwordHash,
            CreatedAt = DateTime.UtcNow,
            IdentityProviderLink = new IdentityProviderLink { Status = IdentityProviderUserStatus.Pending }
        };

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            ctx.Users.Add(user);
            await ctx.SaveChangesAsync();
        }

        var pending = await service.GetPendingUsersAsync();
        pending.Single(p => p.UserId == user.Id).IsExistingAccount.Should().Be(expected);
    }

    [Fact]
    public async Task GetPendingUsersAsync_ReturnsPendingUsers()
    {
        var provider = BuildProvider();
        var service = CreateService();

        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}"));

        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = $"pending_{Guid.NewGuid():N}@example.com",
            Email = $"pending_{Guid.NewGuid():N}@example.com",
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow,
            IdentityProviderLink = new IdentityProviderLink { Status = IdentityProviderUserStatus.Pending, ConnectionId = created.Id }
        };

        await using (var scope = provider.CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            ctx.Users.Add(user);
            await ctx.SaveChangesAsync();
        }

        var pending = await service.GetPendingUsersAsync();
        pending.Should().Contain(p => p.UserId == user.Id);

        (await service.ApproveUserAsync(user.Id)).Should().BeTrue();

        await using (var scope = provider.CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var stored = await ctx.Users.AsTracking().Include(u => u.IdentityProviderLink).FirstAsync(u => u.Id == user.Id);
            stored.IdentityProviderLink!.Status.Should().Be(IdentityProviderUserStatus.Approved);
        }

        (await service.RejectUserAsync(user.Id)).Should().BeTrue();

        await using (var scope = provider.CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var stored = await ctx.Users.AsTracking().Include(u => u.IdentityProviderLink).FirstAsync(u => u.Id == user.Id);
            stored.IdentityProviderLink!.Status.Should().Be(IdentityProviderUserStatus.Rejected);
        }

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task RefreshAsync_WithValidResponse_StoresMetadata()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<EntityDescriptor />", Encoding.UTF8, "application/xml")
        });

        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}") with
        {
            MetadataUrl = "http://93.184.216.34/metadata"
        });

        (await service.RefreshAsync(created.Id)).Should().BeTrue();

        var reloaded = await service.GetConnectionAsync(created.Id);
        reloaded!.HasMetadata.Should().BeTrue();
        reloaded.RefreshError.Should().BeNull();

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task RefreshAsync_WithOversizedResponse_RecordsError()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string('x', IdentityProviderDocumentDownloader.MaxDocumentBytes + 1), Encoding.UTF8, "application/xml")
        });

        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}") with
        {
            MetadataUrl = "http://93.184.216.34/metadata"
        });

        (await service.RefreshAsync(created.Id)).Should().BeFalse();

        var reloaded = await service.GetConnectionAsync(created.Id);
        reloaded!.HasMetadata.Should().BeFalse();
        reloaded.RefreshError.Should().Contain("larger than");

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task RefreshAsync_WithBlockedHost_RecordsError()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<EntityDescriptor />", Encoding.UTF8, "application/xml")
        });

        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}") with
        {
            MetadataUrl = "http://169.254.169.254/latest/meta-data"
        });

        (await service.RefreshAsync(created.Id)).Should().BeFalse();

        var reloaded = await service.GetConnectionAsync(created.Id);
        reloaded!.HasMetadata.Should().BeFalse();
        reloaded.RefreshError.Should().Contain("blocked address");

        await service.DeleteConnectionAsync(created.Id);
    }

    [Fact]
    public async Task RefreshAsync_WithNonHttpUrl_RecordsError()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<EntityDescriptor />", Encoding.UTF8, "application/xml")
        });

        var created = await service.CreateConnectionAsync(CreateRequest($"saml_{Guid.NewGuid():N}") with
        {
            MetadataUrl = "file:///etc/passwd"
        });

        (await service.RefreshAsync(created.Id)).Should().BeFalse();

        var reloaded = await service.GetConnectionAsync(created.Id);
        reloaded!.HasMetadata.Should().BeFalse();
        reloaded.RefreshError.Should().Contain("http or https");

        await service.DeleteConnectionAsync(created.Id);
    }
}
