using Sigil.Application.Models.Uploads;

namespace Sigil.Application.Interfaces;

/// <summary>Tokens with which a build uploads source maps and debug files to a project.</summary>
public interface IUploadTokenService
{
    Task<List<UploadTokenSummary>> ListAsync(int projectId);
    Task<UploadTokenCreated> CreateAsync(int projectId, string name);
    Task<bool> DeleteAsync(int projectId, int tokenId);
}

public interface IUploadAuthenticator
{
    /// <returns>The project the token is for, or <c>null</c> if it is not valid.</returns>
    Task<UploadProject?> AuthenticateAsync(string token);
}
