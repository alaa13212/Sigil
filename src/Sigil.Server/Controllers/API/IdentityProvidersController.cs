using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Server.Auditing;
using Sigil.Server.Auth.IdentityProviders;
using Sigil.Server.Auth.Oidc;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/identity-providers")]
[Authorize(Policy = SigilPermissions.CanAccessAdmin)]
public class IdentityProvidersController(
    IIdentityProviderService connectionService,
    IdentityProviderRegistry registry,
    ILogger<IdentityProvidersController> logger) : SigilController
{
    [AllowAnonymous]
    [HttpGet("available")]
    public async Task<IActionResult> Available()
        => Ok(await connectionService.GetEnabledConnectionsAsync());

    [HttpGet]
    public async Task<IActionResult> List()
        => Ok(await connectionService.GetConnectionsAsync());

    [HttpGet("endpoints")]
    public async Task<IActionResult> Endpoints()
        => Ok(await connectionService.GetEndpointsAsync());

    [Audited(typeof(IdentityProviderConnection))]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] IdentityProviderConnectionRequest request)
    {
        if (Validate(request, null) is { } error) return BadRequest(new { error });

        var created = await connectionService.CreateConnectionAsync(request);

        return CreatedAtAction(nameof(List), await ReloadAsync(created));
    }

    [Audited(typeof(IdentityProviderConnection), "id")]
    [Audited(typeof(IdentityProviderGroupMapping), "id=IdentityProviderConnectionId")]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] IdentityProviderConnectionRequest request)
    {
        var existing = await connectionService.GetConnectionAsync(id);
        if (existing is null) return NotFound();

        if (Validate(request, existing) is { } error) return BadRequest(new { error });

        var updated = await connectionService.UpdateConnectionAsync(id, request);
        if (updated is null) return NotFound();

        return Ok(await ReloadAsync(updated));
    }

    [Audited(typeof(IdentityProviderConnection), "id")]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var deleted = await connectionService.DeleteConnectionAsync(id);
        if (!deleted) return NotFound();

        await registry.RefreshAsync();

        return NoContent();
    }

    [Audited(typeof(IdentityProviderConnection), "id")]
    [HttpPost("{id:guid}/refresh")]
    public async Task<IActionResult> Refresh(Guid id)
    {
        if (await connectionService.GetConnectionAsync(id) is null) return NotFound();

        var refreshed = await connectionService.RefreshAsync(id);
        await registry.RefreshAsync();

        var result = await connectionService.GetConnectionAsync(id);

        return refreshed
            ? Ok(result)
            : BadRequest(new { error = result?.RefreshError ?? "The identity provider could not be reached." });
    }

    internal static string? Validate(IdentityProviderConnectionRequest request, IdentityProviderConnectionResponse? existing)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return "A name is required.";

        if (existing is not null && existing.ProviderType != request.ProviderType)
            return "The protocol of a connection cannot be changed. Create a new connection instead.";

        if (request.ProviderType == IdentityProviderType.Saml)
            return string.IsNullOrWhiteSpace(request.EntityId) ? "An identity provider entity id is required." : null;

        if (request.ProviderType != IdentityProviderType.Oidc)
            return "The protocol is not supported.";

        if (!OidcSchemes.IsValidIssuer(request.Issuer?.Trim()))
            return "The issuer must be an absolute https URL.";

        if (string.IsNullOrWhiteSpace(request.ClientId))
            return "A client id is required.";

        // Otherwise the stored secret, which is never shown, would be sent to the new issuer.
        if (existing is { HasClientSecret: true }
            && existing.Issuer != request.Issuer?.Trim()
            && string.IsNullOrWhiteSpace(request.ClientSecret))
            return "Enter the client secret again when changing the issuer.";

        return null;
    }

    private async Task<IdentityProviderConnectionResponse> ReloadAsync(IdentityProviderConnectionResponse connection)
    {
        var canRefresh = connection.ProviderType == IdentityProviderType.Oidc || !string.IsNullOrWhiteSpace(connection.MetadataUrl);

        if (canRefresh && !await connectionService.RefreshAsync(connection.Id))
            logger.LogWarning("The identity provider document for connection {Id} could not be loaded.", connection.Id);

        await registry.RefreshAsync();

        return await connectionService.GetConnectionAsync(connection.Id) ?? connection;
    }
}
