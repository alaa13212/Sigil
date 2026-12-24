namespace Sigil.Server.Client.Services;

/// <summary>Runs changes the user asked for, and tells them how it went.</summary>
public sealed class ActionRunner(ToastService toasts, ConfirmService confirm, RefusalLog refusals, AccessDirectory access)
{
    public const string PermissionMessage = "You do not have permission to do this. Ask an admin of the team or an administrator.";
    private const string UnreachableMessage = "The server did not answer. Check your connection and try again.";

    /// <summary>Runs <paramref name="action"/> and returns whether it succeeded.</summary>
    /// <param name="action">Performs the change; returns <c>false</c> when the server refused it.</param>
    /// <param name="failure">Shown when the change was not made.</param>
    /// <param name="success">Shown when it was; leave out when the page itself makes it visible.</param>
    public async Task<bool> RunAsync(Func<Task<bool>> action, string failure, string? success = null)
    {
        var refusedBefore = refusals.Count;
        try
        {
            if (await action())
            {
                if (success is not null)
                    toasts.Success(success);
                return true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or ArgumentException or InvalidOperationException)
        {
            // Reported below, the same way as a refusal
        }

        toasts.Error(WasRefusedSince(refusedBefore) ? PermissionMessage : failure);
        return false;
    }

    /// <inheritdoc cref="RunAsync(Func{Task{bool}}, string, string?)"/>
    public Task<bool> RunAsync(Func<Task> action, string failure, string? success = null) =>
        RunAsync(async () =>
        {
            await action();
            return true;
        }, failure, success);

    /// <summary>Runs <paramref name="action"/> for a form that shows its own error, next to what the user typed.</summary>
    /// <param name="action">Performs the change.</param>
    /// <param name="failure">What went wrong when the server rejected the values.</param>
    /// <returns>The message to show, or <c>null</c> when the change was made.</returns>
    public async Task<string?> TryAsync(Func<Task> action, string failure)
    {
        var refusedBefore = refusals.Count;
        try
        {
            await action();
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or ArgumentException or InvalidOperationException)
        {
            if (WasRefusedSince(refusedBefore)) return PermissionMessage;
            return ex switch
            {
                HttpRequestException { StatusCode: null } => UnreachableMessage,
                HttpRequestException => failure,
                _ => ex.Message,
            };
        }
    }

    /// <summary>Asks for confirmation first; returns <c>false</c> when the user backed out or the change failed.</summary>
    public async Task<bool> ConfirmAndRunAsync(ConfirmRequest request, Func<Task<bool>> action, string failure, string? success = null) =>
        await confirm.AskAsync(request.Title, request.Message, request.ConfirmLabel) && await RunAsync(action, failure, success);

    /// <inheritdoc cref="ConfirmAndRunAsync(ConfirmRequest, Func{Task{bool}}, string, string?)"/>
    public async Task<bool> ConfirmAndRunAsync(ConfirmRequest request, Func<Task> action, string failure, string? success = null) =>
        await confirm.AskAsync(request.Title, request.Message, request.ConfirmLabel) && await RunAsync(action, failure, success);

    private bool WasRefusedSince(int count)
    {
        if (refusals.Count == count) return false;

        // The role changed since the page was opened, so the next page has to ask again what it may offer
        access.Refresh();
        return true;
    }
}
