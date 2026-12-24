using Sigil.Application.Models.Auth;

namespace Sigil.Application.Interfaces;

/// <summary>Tells what the signed-in user can reach, so the interface offers only what they can use.</summary>
public interface IUserAccessService
{
    /// <summary>Roles of the current user in teams and projects; empty when nobody is signed in.</summary>
    Task<UserAccess> GetAccessAsync();
}
