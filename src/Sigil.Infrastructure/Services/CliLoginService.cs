using System.Globalization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;

namespace Sigil.Infrastructure.Services;

internal class CliLoginService(CliLoginStore store, IApiTokenService tokens, IDateTime dateTime) : ICliLoginService, ICliLoginApprovalService
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromDays(90);

    private const int PollSeconds = 2;
    private const int MaxNameLength = 60;

    public StartCliLoginResponse? Start(string? clientName) =>
        store.Add(CleanName(clientName)) is { } codes
            ? new StartCliLoginResponse(codes.DeviceCode, codes.UserCode, (int)CliLoginStore.Lifetime.TotalSeconds, PollSeconds)
            : null;

    public async Task<CompleteCliLoginResponse> CompleteAsync(string deviceCode)
    {
        var (status, userId, clientName) = store.Take(deviceCode);
        if (status != CliLoginStatus.Approved) return new CompleteCliLoginResponse(status);

        // Created only now, so that its secret is never kept
        var token = await tokens.CreateAsync(userId!.Value, $"Sigil CLI on {clientName}", dateTime.UtcNow + TokenLifetime);
        return new CompleteCliLoginResponse(status, token.Token, token.ExpiresAt);
    }

    public Task<PendingCliLogin?> FindAsync(string userCode) => Task.FromResult(store.Find(userCode));

    public Task<bool> DecideAsync(Guid userId, string userCode, bool approve) =>
        Task.FromResult(store.Decide(userCode, approve ? userId : null));

    /// <summary>The name comes from anybody, and is shown to the user who decides.</summary>
    private static string CleanName(string? name)
    {
        var visible = string.Concat((name ?? "").Where(c => char.GetUnicodeCategory(c)
            is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))).Trim();
        if (visible.Length > MaxNameLength) visible = visible[..MaxNameLength];
        return visible.Length == 0 ? "an unnamed machine" : visible;
    }
}
