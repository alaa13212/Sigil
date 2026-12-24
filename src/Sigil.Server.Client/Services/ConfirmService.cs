namespace Sigil.Server.Client.Services;

/// <param name="ConfirmLabel">Label of the button that goes ahead; names the action, as in "Delete rule".</param>
public sealed record ConfirmRequest(string Title, string Message, string ConfirmLabel);

/// <summary>Asks the user to confirm an action that cannot be undone.</summary>
public sealed class ConfirmService
{
    private TaskCompletionSource<bool>? _pending;

    public ConfirmRequest? Current { get; private set; }

    public event Action? Changed;

    /// <summary>Shows the confirmation and returns whether the user went ahead.</summary>
    public Task<bool> AskAsync(string title, string message, string confirmLabel)
    {
        _pending?.TrySetResult(false);
        _pending = new TaskCompletionSource<bool>();
        Current = new ConfirmRequest(title, message, confirmLabel);
        Changed?.Invoke();
        return _pending.Task;
    }

    public void Answer(bool confirmed)
    {
        var pending = _pending;
        _pending = null;
        Current = null;
        Changed?.Invoke();
        pending?.TrySetResult(confirmed);
    }
}
