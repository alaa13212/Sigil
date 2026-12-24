namespace Sigil.Application.Models.Auth;

/// <summary>Where <c>sigil login</c> sends the user to approve it.</summary>
public static class CliLoginDefaults
{
    public const string PagePath = "cli/login";
}

/// <param name="ClientName">Name of the machine that asks, to recognize it by.</param>
public record StartCliLoginRequest(string? ClientName);

/// <param name="DeviceCode">Secret of the program that asks, which it exchanges for the token.</param>
/// <param name="UserCode">Short code that the user compares in the terminal and the browser.</param>
/// <param name="ExpiresIn">Seconds the user has to decide.</param>
/// <param name="Interval">Seconds to wait between two attempts to get the token.</param>
public record StartCliLoginResponse(string DeviceCode, string UserCode, int ExpiresIn, int Interval);

public record CompleteCliLoginRequest(string DeviceCode);

public enum CliLoginStatus
{
    Pending,
    Approved,
    Denied,

    /// <summary>Too old, already completed or never started, which are not told apart.</summary>
    Expired,
}

/// <param name="Token">The API token, present once when the login was approved.</param>
public record CompleteCliLoginResponse(CliLoginStatus Status, string? Token = null, DateTime? ExpiresAt = null);

/// <summary>A login that waits for the decision of the user.</summary>
/// <param name="ClientName">What the program calls itself. Anybody can claim any name.</param>
public record PendingCliLogin(string UserCode, string ClientName);

public record DecideCliLoginRequest(string UserCode, bool Approve);

public record RevokeCliTokenRequest(string Token);
