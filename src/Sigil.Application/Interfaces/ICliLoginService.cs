using Sigil.Application.Models.Auth;

namespace Sigil.Application.Interfaces;

/// <summary>The side of a login that <c>sigil</c> takes: it starts one and waits for its token.</summary>
public interface ICliLoginService
{
    /// <returns>The codes of the login, or <c>null</c> when too many are waiting already.</returns>
    StartCliLoginResponse? Start(string? clientName);

    /// <summary>Creates the token of an approved login. A login gives one token at most.</summary>
    Task<CompleteCliLoginResponse> CompleteAsync(string deviceCode);
}

/// <summary>The side of a login that the signed-in user takes in the browser.</summary>
public interface ICliLoginApprovalService
{
    /// <returns>The login, or <c>null</c> when none waits under this code.</returns>
    Task<PendingCliLogin?> FindAsync(string userCode);

    /// <summary>Lets the program read as <paramref name="userId"/>, or refuses it.</summary>
    /// <returns>Whether the login was still waiting.</returns>
    Task<bool> DecideAsync(Guid userId, string userCode, bool approve);
}
