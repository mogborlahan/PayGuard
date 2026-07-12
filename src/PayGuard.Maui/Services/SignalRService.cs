using Microsoft.AspNetCore.SignalR.Client;

namespace PayGuard.Maui.Services;

public interface ISignalRService : IAsyncDisposable
{
    bool IsTransactionConnected { get; }
    bool IsNotificationConnected { get; }
    Task StartTransactionConnectionAsync();
    Task StartNotificationConnectionAsync(string accessToken, string userId);
    Task JoinTransactionGroupAsync(string transactionId);
    Task LeaveTransactionGroupAsync(string transactionId);

    event Action<string, string>? TransactionStatusChanged; // (transactionId, newStatus)
    event Action? NotificationReceived;
}

public class SignalRService : ISignalRService
{
    private HubConnection? _transactionHub;
    private HubConnection? _notificationHub;
    private readonly Func<string> _getBaseUrl;

    public bool IsTransactionConnected => _transactionHub?.State == HubConnectionState.Connected;
    public bool IsNotificationConnected => _notificationHub?.State == HubConnectionState.Connected;

    public event Action<string, string>? TransactionStatusChanged;
    public event Action? NotificationReceived;

    public SignalRService(Func<string> getBaseUrl)
    {
        _getBaseUrl = getBaseUrl;
    }

    public async Task StartTransactionConnectionAsync()
    {
        if (_transactionHub is not null && _transactionHub.State != HubConnectionState.Disconnected)
            return;

        var baseUrl = _getBaseUrl();
        _transactionHub = new HubConnectionBuilder()
            .WithUrl($"{baseUrl}/hubs/transaction")
            .WithAutomaticReconnect(new[] { TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) })
            .Build();

        _transactionHub.On<string, string>("TransactionStatusChanged", (transactionId, status) =>
        {
            TransactionStatusChanged?.Invoke(transactionId, status);
        });

        _transactionHub.Closed += async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            try { await _transactionHub.StartAsync(); }
            catch { /* will retry via Closed event */ }
        };

        await _transactionHub.StartAsync();
    }

    public async Task StartNotificationConnectionAsync(string accessToken, string userId)
    {
        if (_notificationHub is not null && _notificationHub.State != HubConnectionState.Disconnected)
            return;

        var baseUrl = _getBaseUrl();
        _notificationHub = new HubConnectionBuilder()
            .WithUrl($"{baseUrl}/hubs/notification", options =>
            {
                options.AccessTokenProvider = () => Task.FromResult(accessToken)!;
            })
            .WithAutomaticReconnect(new[] { TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) })
            .Build();

        _notificationHub.On("NotificationReceived", () =>
        {
            NotificationReceived?.Invoke();
        });

        _notificationHub.Closed += async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            try { await _notificationHub.StartAsync(); }
            catch { /* will retry via Closed event */ }
        };

        await _notificationHub.StartAsync();

        if (_notificationHub.State == HubConnectionState.Connected)
        {
            await _notificationHub.InvokeAsync("JoinUserGroup", userId);
        }
    }

    public async Task JoinTransactionGroupAsync(string transactionId)
    {
        if (_transactionHub?.State == HubConnectionState.Connected)
            await _transactionHub.InvokeAsync("JoinTransactionGroup", transactionId);
    }

    public async Task LeaveTransactionGroupAsync(string transactionId)
    {
        if (_transactionHub?.State == HubConnectionState.Connected)
            await _transactionHub.InvokeAsync("LeaveTransactionGroup", transactionId);
    }

    public async ValueTask DisposeAsync()
    {
        if (_transactionHub is not null)
            await _transactionHub.DisposeAsync();
        if (_notificationHub is not null)
            await _notificationHub.DisposeAsync();
    }
}
