using Microsoft.AspNetCore.DataProtection;

namespace Sigil.Infrastructure.Services;

internal class TokenEncryptionService(IDataProtectionProvider protectionProvider)
{
    // Stryker disable once String : purpose string is arbitrary; encrypt+decrypt within the same service instance always use the same value
    private readonly IDataProtector _protector =
        protectionProvider.CreateProtector("Sigil.SourceCode.AccessToken");

    // Stryker disable once String : purpose string is arbitrary; encrypt+decrypt within the same service instance always use the same value
    private readonly IDataProtector _clientSecretProtector =
        protectionProvider.CreateProtector("Sigil.IdentityProvider.ClientSecret");

    public string Encrypt(string token) => _protector.Protect(token);
    public string Decrypt(string encrypted) => _protector.Unprotect(encrypted);

    public string EncryptClientSecret(string secret) => _clientSecretProtector.Protect(secret);
    public string DecryptClientSecret(string encrypted) => _clientSecretProtector.Unprotect(encrypted);
}
