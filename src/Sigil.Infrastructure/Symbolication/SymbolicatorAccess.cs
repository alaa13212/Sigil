using System.Security.Cryptography;
using System.Text;
using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>
/// Makes the tokens with which Symbolicator fetches debug files. They hold until Sigil restarts, and stay the same until
/// then, as Symbolicator remembers its lookups by them.
/// </summary>
internal class SymbolicatorAccess : ISymbolicatorAccess
{
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);

    public string TokenFor(int projectId) => Convert.ToHexStringLower(HMACSHA256.HashData(_secret, BitConverter.GetBytes(projectId)));

    public bool IsValid(int projectId, string token) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(TokenFor(projectId)));
}
