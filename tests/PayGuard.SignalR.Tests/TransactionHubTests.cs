using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace PayGuard.SignalR.Tests;

/// <summary>
/// Tests for TransactionHub — real-time transaction updates via SignalR.
/// TransactionHub is hosted by PayGuard.Web (port 5001).
/// </summary>
public class TransactionHubTests : IClassFixture<SignalRTestFixture>
{
    private readonly SignalRTestFixture _fixture;

    public TransactionHubTests(SignalRTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task JoinTransactionGroup_ThenClientReceivesTransactionNotification()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("TransactionUpdated", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinTransactionGroup", "txn-1");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-1")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-1", eventType = "funded" });

        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
    }

    [Fact]
    public async Task JoinUserGroup_ThenClientReceivesUserNotification()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("TransactionUpdated", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinUserGroup", "42");

        await _fixture.TransactionHubContext.Clients
            .Group("user:42")
            .SendAsync("TransactionUpdated", new { userId = "42", eventType = "update" });

        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
    }

    [Fact]
    public async Task LeaveTransactionGroup_ThenClientDoesNotReceiveNotification()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("TransactionUpdated", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinTransactionGroup", "txn-leave");
        await connection.InvokeAsync("LeaveTransactionGroup", "txn-leave");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-leave")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-leave", eventType = "released" });

        var completed = await Task.WhenAny(received.Task, Task.Delay(2000));
        Assert.False(completed == received.Task,
            "Client received notification after leaving the group");
    }

    [Fact]
    public async Task TransactionUpdates_AreScopedToTransactionGroup()
    {
        await using var connA = CreateConnection();
        var receivedA = new TaskCompletionSource<object>();
        connA.On<object>("TransactionUpdated", data => receivedA.TrySetResult(data));

        await using var connB = CreateConnection();
        var receivedB = false;
        connB.On<object>("TransactionUpdated", _ => receivedB = true);

        await connA.StartAsync();
        await connB.StartAsync();
        await connA.InvokeAsync("JoinTransactionGroup", "txn-scope-a");
        await connB.InvokeAsync("JoinTransactionGroup", "txn-scope-b");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-scope-a")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-scope-a" });

        var resultA = await receivedA.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(resultA);
        await Task.Delay(500);
        Assert.False(receivedB, "Client B received update for transaction A");
    }

    private HubConnection CreateConnection()
    {
        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/transaction", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.CreateWebHandler();
            })
            .Build();
    }
}

/// <summary>
/// Tests for NotificationHub — real-time notification delivery via SignalR.
/// NotificationHub is hosted by PayGuard.Web (port 5001).
/// </summary>
public class NotificationHubTests : IClassFixture<SignalRTestFixture>
{
    private readonly SignalRTestFixture _fixture;

    public NotificationHubTests(SignalRTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task JoinUserGroup_ThenClientReceivesNotification()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("NotificationReceived", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinUserGroup", "user-42");

        await _fixture.NotificationHubContext.Clients
            .Group("user:user-42")
            .SendAsync("NotificationReceived", new { userId = "user-42", type = "dispute_opened" });

        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
    }

    [Fact]
    public async Task LeaveUserGroup_ThenClientDoesNotReceiveNotification()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("NotificationReceived", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinUserGroup", "user-leave");
        await connection.InvokeAsync("LeaveUserGroup", "user-leave");

        await _fixture.NotificationHubContext.Clients
            .Group("user:user-leave")
            .SendAsync("NotificationReceived", new { userId = "user-leave" });

        var completed = await Task.WhenAny(received.Task, Task.Delay(2000));
        Assert.False(completed == received.Task,
            "Client received notification after leaving the user group");
    }

    [Fact]
    public async Task DifferentUsers_ReceiveOnlyTheirOwnNotifications()
    {
        await using var connA = CreateConnection();
        var receivedA = new TaskCompletionSource<object>();
        connA.On<object>("NotificationReceived", data => receivedA.TrySetResult(data));

        await using var connB = CreateConnection();
        var receivedB = false;
        connB.On<object>("NotificationReceived", _ => receivedB = true);

        await connA.StartAsync();
        await connB.StartAsync();
        await connA.InvokeAsync("JoinUserGroup", "user-a");
        await connB.InvokeAsync("JoinUserGroup", "user-b");

        await _fixture.NotificationHubContext.Clients
            .Group("user:user-b")
            .SendAsync("NotificationReceived", new { userId = "user-b", type = "kyc_approved" });

        // Wait for notification to be delivered
        await Task.Delay(1000);
        Assert.True(receivedB, "User B should have received notification");
        Assert.False(receivedA.Task.IsCompleted, "User A received notification intended for User B");
    }

    private HubConnection CreateConnection()
    {
        var authHeader = _fixture.CreateUserAuthHeader();
        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/notification", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.CreateWebHandler();
                options.Headers = new Dictionary<string, string>
                {
                    ["Authorization"] = authHeader
                };
            })
            .Build();
    }
}
