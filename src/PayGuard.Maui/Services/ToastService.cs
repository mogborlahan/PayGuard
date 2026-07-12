namespace PayGuard.Maui.Services;

public enum ToastType { Info, Success, Warning, Error }

public class ToastMessage
{
    public string Text { get; set; } = "";
    public ToastType Type { get; set; } = ToastType.Info;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public interface IToastService
{
    event Action<ToastMessage>? ToastAdded;
    void Show(string message, ToastType type = ToastType.Info);
    void ShowSuccess(string message);
    void ShowError(string message);
    void ShowWarning(string message);
}

public class ToastService : IToastService
{
    public event Action<ToastMessage>? ToastAdded;

    public void Show(string message, ToastType type = ToastType.Info)
    {
        ToastAdded?.Invoke(new ToastMessage { Text = message, Type = type });
    }

    public void ShowSuccess(string message) => Show(message, ToastType.Success);
    public void ShowError(string message) => Show(message, ToastType.Error);
    public void ShowWarning(string message) => Show(message, ToastType.Warning);
}
