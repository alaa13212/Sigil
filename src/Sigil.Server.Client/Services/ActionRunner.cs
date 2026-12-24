namespace Sigil.Server.Client.Services;

/// <summary>Runs changes the user asked for, and tells them how it went.</summary>
public sealed class ActionRunner(ToastService toasts, ConfirmService confirm)
{
    /// <summary>Runs <paramref name="action"/> and returns whether it succeeded.</summary>
    /// <param name="action">Performs the change; returns <c>false</c> when the server refused it.</param>
    /// <param name="failure">Shown when the change was not made.</param>
    /// <param name="success">Shown when it was; leave out when the page itself makes it visible.</param>
    public async Task<bool> RunAsync(Func<Task<bool>> action, string failure, string? success = null)
    {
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

        toasts.Error(failure);
        return false;
    }

    /// <inheritdoc cref="RunAsync(Func{Task{bool}}, string, string?)"/>
    public Task<bool> RunAsync(Func<Task> action, string failure, string? success = null) =>
        RunAsync(async () =>
        {
            await action();
            return true;
        }, failure, success);

    /// <summary>Tells the user that a list on the page is empty because it could not be loaded.</summary>
    public void ReportLoadFailure() => toasts.Error("Could not load this page. Check your connection and reload.");

    /// <summary>Asks for confirmation first; returns <c>false</c> when the user backed out or the change failed.</summary>
    public async Task<bool> ConfirmAndRunAsync(ConfirmRequest request, Func<Task<bool>> action, string failure, string? success = null) =>
        await confirm.AskAsync(request.Title, request.Message, request.ConfirmLabel) && await RunAsync(action, failure, success);

    /// <inheritdoc cref="ConfirmAndRunAsync(ConfirmRequest, Func{Task{bool}}, string, string?)"/>
    public async Task<bool> ConfirmAndRunAsync(ConfirmRequest request, Func<Task> action, string failure, string? success = null) =>
        await confirm.AskAsync(request.Title, request.Message, request.ConfirmLabel) && await RunAsync(action, failure, success);
}
