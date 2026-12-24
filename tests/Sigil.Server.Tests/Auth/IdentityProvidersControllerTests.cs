using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Enums;
using Sigil.Server.Controllers.API;

namespace Sigil.Server.Tests.Auth;

public class IdentityProvidersControllerTests
{
    private static readonly IdentityProviderConnectionRequest Oidc = new(
        "idp", IdentityProviderType.Oidc, Issuer: "https://idp.example.com", ClientId: "sigil");

    private static IdentityProviderConnectionResponse Existing(IdentityProviderType type) => new(
        Guid.NewGuid(), "idp", type, null, null, null, "https://idp.example.com", "sigil", true, null, false, null, null,
        true, false, "email", "name", "groups", null, [], DateTime.UtcNow, DateTime.UtcNow);

    [Theory]
    [InlineData("http://idp.example.com")]
    [InlineData("idp.example.com")]
    [InlineData(null)]
    public void Validate_RequiresHttpsIssuer(string? issuer) =>
        IdentityProvidersController.Validate(Oidc with { Issuer = issuer }, null).Should().Contain("https");

    [Fact]
    public void Validate_RequiresClientId() =>
        IdentityProvidersController.Validate(Oidc with { ClientId = " " }, null).Should().Contain("client id");

    [Fact]
    public void Validate_SamlRequiresEntityId() =>
        IdentityProvidersController.Validate(new IdentityProviderConnectionRequest("idp"), null).Should().Contain("entity id");

    [Fact]
    public void Validate_RefusesProtocolChange() =>
        IdentityProvidersController.Validate(Oidc, Existing(IdentityProviderType.Saml)).Should().Contain("protocol");

    [Fact]
    public void Validate_IssuerChange_RequiresTheSecretAgain()
    {
        var existing = Existing(IdentityProviderType.Oidc);
        var moved = Oidc with { Issuer = "https://evil.example.com" };

        IdentityProvidersController.Validate(moved, existing).Should().Contain("secret");
        IdentityProvidersController.Validate(moved with { ClientSecret = "new" }, existing).Should().BeNull();
        IdentityProvidersController.Validate(Oidc, existing).Should().BeNull();
    }
}
