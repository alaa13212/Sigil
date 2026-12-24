using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Domain.Enums;

namespace Sigil.Server.Client.Services;

/// <summary>What the signed-in user can reach, loaded once and shared by every page that offers an action.</summary>
public sealed class AccessDirectory(IUserAccessService accessService)
{
    /// <summary>
    /// Used while the permissions cannot be loaded. It hides nothing: the server still refuses what is not allowed,
    /// and a page without its actions would be harder to understand than a refusal.
    /// </summary>
    private static readonly UserAccess Unknown =
        new(true, new Dictionary<int, TeamRole>(), new Dictionary<int, TeamRole>());

    private Task<UserAccess>? _access;

    public async Task<UserAccess> GetAsync()
    {
        var request = _access ??= accessService.GetAccessAsync();
        try
        {
            return await request;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            if (_access == request)
                _access = null;
            return Unknown;
        }
    }

    /// <summary>Reads the permissions again on the next use, after a team or project changed.</summary>
    public void Refresh() => _access = null;
}
