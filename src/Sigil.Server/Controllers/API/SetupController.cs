using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Server.Auditing;
using Sigil.Server.Auth.Saml;
using Sigil.Server.Framework;

namespace Sigil.Server.Controllers.API;

[ApiController]
[Route("api/setup")]
public class SetupController(
    ISetupService setupService,
    Saml2OptionsCache samlOptionsCache) : SigilController
{
    [HttpGet("status")]
    [AllowAnonymous]
    public async Task<IActionResult> Status()
    {
        return Ok(await setupService.GetSetupStatusAsync());
    }

    [HttpGet("db-status")]
    [Authorize(Policy = "SetupNotComplete")]
    public async Task<IActionResult> DbStatus()
    {
        return Ok(await setupService.GetDbStatusAsync());
    }

    [NotAudited("Nobody has an account yet.")]
    [HttpPost("migrate")]
    [Authorize(Policy = "SetupNotComplete")]
    public async Task<IActionResult> Migrate()
    {
        var migrated = await setupService.MigrateAsync();
        return migrated ? Ok(new { success = true }) : BadRequest(new { error = "Setup is already complete." });
    }

    [NotAudited("Nobody has an account yet.")]
    [HttpPost("initialize")]
    [Authorize(Policy = "SetupNotComplete")]
    public async Task<IActionResult> Initialize([FromBody] SetupRequest request)
    {
        var result = await setupService.InitializeAsync(request);

        if (result.Succeeded)
        {
            samlOptionsCache.Invalidate();
        }

        return result.Succeeded ? Ok(result) : BadRequest(new { errors = result.Errors });
    }

    [HttpGet("maintenance/has-pending")]
    [Authorize(Policy = SigilPermissions.CanAccessAdmin)]
    public async Task<IActionResult> HasPendingMigrations()
    {
        var hasPending = await setupService.HasPendingMigrationsAsync();
        return Ok(new { hasPending });
    }

    [HttpGet("maintenance/db-status")]
    [Authorize(Policy = SigilPermissions.CanAccessAdmin)]
    public async Task<IActionResult> MaintenanceDbStatus()
    {
        return Ok(await setupService.GetMaintenanceDbStatusAsync());
    }

    [NotAudited("Part of an update, which the list of migrations shows.")]
    [HttpPost("maintenance/migrate")]
    [Authorize(Policy = SigilPermissions.CanAccessAdmin)]
    public async Task<IActionResult> MaintenanceMigrate()
    {
        await setupService.ApplyPendingMigrationsAsync();
        return Ok(new { success = true });
    }
}
