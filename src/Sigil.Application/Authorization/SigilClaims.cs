namespace Sigil.Application.Authorization;

/// <summary>Claims of a signed-in user beyond those of ASP.NET Core Identity.</summary>
public static class SigilClaims
{
    public const string DisplayName = "DisplayName";
}
