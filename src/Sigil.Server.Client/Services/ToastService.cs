namespace Sigil.Server.Client.Services;

public enum ToastKind { Success, Error }

/// <param name="ActionLabel">Label of the button the toast offers, if any.</param>
/// <param name="Action">What that button does.</param>
public sealed record Toast(long Id, ToastKind Kind, string Message, string? ActionLabel, Func<Task>? Action);

/// <summary>Short-lived messages that confirm an action or report its failure.</summary>
public sealed class ToastService
{
    private static readonly TimeSpan SuccessLifetime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ErrorLifetime = TimeSpan.FromSeconds(10);

    private readonly List<Toast> _toasts = [];
    private long _nextId;

    public IReadOnlyList<Toast> Toasts => _toasts;

    public event Action? Changed;

    public void Success(string message, string? actionLabel = null, Func<Task>? action = null) =>
        Show(ToastKind.Success, message, actionLabel, action);

    public void Error(string message) => Show(ToastKind.Error, message, null, null);

    public void Dismiss(long id)
    {
        if (_toasts.RemoveAll(t => t.Id == id) > 0)
            Changed?.Invoke();
    }

    private void Show(ToastKind kind, string message, string? actionLabel, Func<Task>? action)
    {
        var toast = new Toast(++_nextId, kind, message, actionLabel, action);
        _toasts.Add(toast);
        Changed?.Invoke();
        _ = ExpireAsync(toast);
    }

    private async Task ExpireAsync(Toast toast)
    {
        await Task.Delay(toast.Kind == ToastKind.Error ? ErrorLifetime : SuccessLifetime);
        Dismiss(toast.Id);
    }
}
