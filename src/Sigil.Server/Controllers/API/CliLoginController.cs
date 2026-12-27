using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Domain.Enums;
using Sigil.Server.Auditing;
using Sigil.Server.Auth;
using Sigil.Server.Authorization;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

/// <summary>
/// Signs <c>sigil</c> in through the browser: the program starts a login, the user approves its code while signed in,
/// and the program collects an API token.
/// </summary>
[ApiController]
[Route("api/cli-login")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class CliLoginController(ICliLoginService loginService, ICliLoginApprovalService approvalService, IApiTokenService tokenService, IAuditTrail auditTrail) : SigilController
{
    [AllowAnonymous]
    [NotAudited("Part of signing in.")]
    [HttpPost]
    public IActionResult Start([FromBody] StartCliLoginRequest request) =>
        loginService.Start(request.ClientName) is { } login ? Ok(login) : TooManyRequests(TimeSpan.FromMinutes(1));

    [AllowAnonymous]
    [NotAudited("Part of signing in.")]
    [HttpPost("token")]
    public async Task<IActionResult> Complete([FromBody] CompleteCliLoginRequest request) =>
        Ok(await loginService.CompleteAsync(request.DeviceCode));

    /// <summary>Revokes the token in the body. Whoever has it may do so, and is not told whether it was valid.</summary>
    [AllowAnonymous]
    [NotAudited("A program that signs itself out.")]
    [HttpPost("revoke")]
    public async Task<IActionResult> Revoke([FromBody] RevokeCliTokenRequest request)
    {
        await tokenService.RevokeAsync(request.Token);
        return NoContent();
    }

    [Authorize]
    [AnySignedInUser("Shows a login to whoever knows its code.")]
    [CookieOnly]
    [HttpGet("{userCode}")]
    public async Task<IActionResult> Find(string userCode) =>
        await approvalService.FindAsync(userCode) is { } login ? Ok(login) : NotFound();

    [Authorize]
    [AnySignedInUser("Gives a program the caller's own read access.")]
    [NotAudited("Records an approval itself, as the token is only made when the program asks for it.")]
    [HttpPost("decision")]
    public async Task<IActionResult> Decide([FromBody] DecideCliLoginRequest request)
    {
        if (GetUserId() is not { } userId)
            return Unauthorized();

        if (!await approvalService.DecideAsync(userId, request.UserCode, request.Approve))
            return NotFound();

        if (request.Approve)
            await auditTrail.RecordAsync(userId, AuditAction.Created, "API token", "Sign-in of the command line");
        return NoContent();
    }
}
