using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Enums;
using Sigil.Server.Auth.IdentityProviders;
using Sigil.Server.Auth.Oidc;

namespace Sigil.Server.Tests.Auth;

/// <summary>Drives the real OpenID Connect handler against a stub provider.</summary>
public sealed class OidcSignInTests : IAsyncLifetime
{
    private const string Issuer = "https://idp.example.com";
    private const string HostUrl = "https://sigil.example.com";

    private readonly Guid connectionId = Guid.NewGuid();
    private readonly StubProvider provider = new();
    private readonly List<IdentityProviderConnectionRuntimeConfig> configs = [];
    private WebApplication app = null!;
    private HttpClient browser = null!;

    public async Task InitializeAsync()
    {
        configs.Add(Config(connectionId, Issuer));

        var runtime = Substitute.For<IIdentityProviderRuntimeConfigurationService>();
        runtime.GetRuntimeConfigurationsAsync().Returns(_ => Task.FromResult(configs.ToList()));
        var service = Substitute.For<IIdentityProviderService>();
        service.GetConnectionsAsync().Returns([]);
        var appConfig = Substitute.For<IAppConfigService>();
        appConfig.HostUrl.Returns(HostUrl);
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(provider, disposeHandler: false));

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(runtime).AddSingleton(service).AddSingleton(appConfig).AddSingleton(clients);
        builder.Services.AddAuthentication().AddExternalIdentityProviders();

        app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseAuthentication();
        app.MapGet("/ping", () => "pong");
        app.MapGet("/start", () => Results.Challenge(
            new AuthenticationProperties { RedirectUri = "/done" }, [OidcSchemes.For(connectionId)]));
        app.MapGet("/done", async (HttpContext context) =>
        {
            var result = await context.AuthenticateAsync(IdentityProviderSchemes.External);
            return string.Join('\n', result.Principal!.Claims.Select(c => $"{c.Type}={c.Value}"));
        });

        await Registry.RefreshAsync();
        await app.StartAsync();
        browser = NewBrowser();
    }

    public async Task DisposeAsync()
    {
        browser.Dispose();
        await app.DisposeAsync();
    }

    private IdentityProviderRegistry Registry => app.Services.GetRequiredService<IdentityProviderRegistry>();

    private HttpClient NewBrowser() =>
        new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

    private static IdentityProviderConnectionRuntimeConfig Config(Guid id, string issuer) => new(
        id, IdentityProviderType.Oidc, null, null, issuer, "sigil", "s3cret", "email groups", "email", "name", "groups");

    private async Task<System.Collections.Specialized.NameValueCollection> ChallengeAsync()
    {
        var response = await browser.GetAsync("/start");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.GetLeftPart(UriPartial.Path).Should().Be(Issuer + "/authorize");
        return HttpUtility.ParseQueryString(response.Headers.Location.Query);
    }

    private string Callback(string? state) =>
        $"/oidc/callback/{connectionId:D}?code=abc&state={Uri.EscapeDataString(state!)}";

    [Fact]
    public async Task SignIn_CompletesCodeFlowWithPkceAndCollectsClaims()
    {
        var query = await ChallengeAsync();

        query["response_type"].Should().Be("code");
        query["code_challenge_method"].Should().Be("S256");
        query["redirect_uri"].Should().Be($"{HostUrl}/oidc/callback/{connectionId:D}");
        query["scope"].Should().Be("openid email groups");

        provider.Nonce = query["nonce"];
        var callback = await browser.GetAsync(Callback(query["state"]));

        callback.Headers.Location!.OriginalString.Should().Be("/done");
        provider.TokenRequest!["client_secret"].Should().Be("s3cret");
        provider.TokenRequest["code_verifier"].Should().NotBeNullOrEmpty();

        var claims = (await browser.GetStringAsync("/done")).Split('\n');
        claims.Should().Contain(["sub=user-1", "email=user@example.com", "groups=devs", "groups=CN=Ops,DC=example"]);
    }

    [Fact]
    public async Task Callback_WithWrongNonce_RedirectsToLoginWithError()
    {
        var query = await ChallengeAsync();
        provider.Nonce = "someone-elses-nonce";

        var callback = await browser.GetAsync(Callback(query["state"]));

        callback.Headers.Location!.OriginalString.Should().Be("/login?error=sso");
    }

    [Fact]
    public async Task Callback_WithForeignSignature_RedirectsToLoginWithError()
    {
        var query = await ChallengeAsync();
        provider.Nonce = query["nonce"];
        provider.SignWithUnknownKey = true;

        var callback = await browser.GetAsync(Callback(query["state"]));

        callback.Headers.Location!.OriginalString.Should().Be("/login?error=sso");
    }

    [Fact]
    public async Task Callback_InAnotherBrowser_RedirectsToLoginWithError()
    {
        var query = await ChallengeAsync();
        provider.Nonce = query["nonce"];
        using var other = NewBrowser();

        var callback = await other.GetAsync(Callback(query["state"]));

        callback.Headers.Location!.OriginalString.Should().Be("/login?error=sso");
    }

    [Fact]
    public async Task Initialize_WhenTablesAreMissing_DoesNotStopStartup()
    {
        app.Services.GetRequiredService<IIdentityProviderRuntimeConfigurationService>()
            .GetRuntimeConfigurationsAsync()
            .Returns<List<IdentityProviderConnectionRuntimeConfig>>(_ => throw new InvalidOperationException("relation does not exist"));

        var act = () => Registry.InitializeAsync();

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Refresh_AddsAndRemovesSchemesAtRuntime()
    {
        var schemes = app.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        var added = Guid.NewGuid();

        configs.Clear();
        configs.Add(Config(added, "https://second.example.com"));
        await Registry.RefreshAsync();

        (await schemes.GetSchemeAsync(OidcSchemes.For(connectionId))).Should().BeNull();
        (await schemes.GetSchemeAsync(OidcSchemes.For(added))).Should().NotBeNull();
        (await browser.GetAsync("/ping")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_WithInvalidIssuer_DoesNotBreakOtherRequests()
    {
        configs.Add(Config(Guid.NewGuid(), "http://insecure.example.com"));
        await Registry.RefreshAsync();

        (await browser.GetAsync("/ping")).StatusCode.Should().Be(HttpStatusCode.OK);
        await ChallengeAsync();
    }

    private sealed class StubProvider : HttpMessageHandler
    {
        private readonly RsaSecurityKey key = new(RSA.Create(2048)) { KeyId = "key-1" };

        public string? Nonce { get; set; }
        public bool SignWithUnknownKey { get; set; }
        public System.Collections.Specialized.NameValueCollection? TokenRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/.well-known/openid-configuration":
                    return Json(new
                    {
                        issuer = Issuer,
                        authorization_endpoint = Issuer + "/authorize",
                        token_endpoint = Issuer + "/token",
                        userinfo_endpoint = Issuer + "/userinfo",
                        jwks_uri = Issuer + "/jwks"
                    });

                case "/jwks":
                    var parameters = key.Rsa.ExportParameters(false);
                    return Json(new
                    {
                        keys = new[]
                        {
                            new
                            {
                                kty = "RSA", use = "sig", kid = key.KeyId,
                                n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent)
                            }
                        }
                    });

                case "/token":
                    TokenRequest = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
                    return Json(new { access_token = "access", token_type = "Bearer", id_token = CreateIdToken() });

                case "/userinfo":
                    return Json(new { sub = "user-1", email = "user@example.com", groups = new[] { "devs", "CN=Ops,DC=example" } });

                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private string CreateIdToken()
        {
            var signingKey = SignWithUnknownKey ? new RsaSecurityKey(RSA.Create(2048)) { KeyId = key.KeyId } : key;

            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = "sigil",
                Expires = DateTime.UtcNow.AddMinutes(5),
                Subject = new ClaimsIdentity([new Claim("sub", "user-1"), new Claim("nonce", Nonce ?? "")]),
                SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256)
            });
        }

        private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
        };
    }
}
