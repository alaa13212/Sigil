using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Domain.Entities;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/account")]
public class AccountController(IAuthService authService, ICurrentUserService currentUserService, IUserAccessService accessService) : SigilController
{
    [AllowAnonymous]
    [NotAudited("Part of signing in.")]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var result = await authService.LoginAsync(request);
        if (!result.Succeeded)
            return Unauthorized(new { errors = result.Errors });

        return Ok(result.User);
    }

    [Authorize]
    [AnySignedInUser("Returns the caller's own account.")]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser()
    {
        var user = await currentUserService.GetCurrentUserAsync();
        if (user is null)
            return Unauthorized();

        return Ok(user);
    }

    /// <summary>Teams and projects the caller can reach, with their role in each.</summary>
    [Authorize]
    [AnySignedInUser("Returns the caller's own roles.")]
    [HttpGet("access")]
    public async Task<IActionResult> GetAccess() => Ok(await accessService.GetAccessAsync());

    [Authorize]
    [AnySignedInUser("Ends the caller's own session.")]
    [NotAudited("Part of signing in.")]
    [HttpPost("/logout")]
    public async Task<IActionResult> Logout()
    {
        await authService.LogoutAsync();
        return Redirect("/login");
    }

    [Authorize(Policy = SigilPermissions.CanInviteUsers)]
    [HttpGet("users")]
    public async Task<IActionResult> GetAllUsers()
    {
        var users = await authService.GetAllUsersAsync();
        return Ok(users);
    }

    [Authorize(Policy = SigilPermissions.CanInviteUsers)]
    [Audited(typeof(User))]
    [HttpPost("invite")]
    public async Task<IActionResult> Invite([FromBody] InviteRequest request)
    {
        var result = await authService.InviteUserAsync(request);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors });

        return Ok(new { result.Email, result.ActivationUri });
    }

    [Authorize(Policy = SigilPermissions.CanInviteUsers)]
    [Audited(typeof(User), "userId=Id")]
    [HttpPut("users/{userId:guid}/admin")]
    public async Task<IActionResult> SetAdmin(Guid userId, [FromBody] SetAdminRequest request)
    {
        await authService.SetUserAdminAsync(userId, request.IsAdmin);
        return NoContent();
    }

    [AllowAnonymous]
    [NotAudited("The invitation is recorded.")]
    [HttpPost("activate")]
    public async Task<IActionResult> Activate([FromBody] ActivateRequest request)
    {
        var result = await authService.ActivateAccountAsync(request);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors });

        return Ok(result.User);
    }
}

public record SetAdminRequest(bool IsAdmin);
