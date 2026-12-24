using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Sigil.Application.Authorization;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Services;

/// <summary>Adds the display name to the sign-in, so that every page names the user the same way without asking for it.</summary>
internal sealed class UserClaimsFactory(
    UserManager<User> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<User, IdentityRole<Guid>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(User user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (!string.IsNullOrWhiteSpace(user.DisplayName))
            identity.AddClaim(new Claim(SigilClaims.DisplayName, user.DisplayName));
        return identity;
    }
}
