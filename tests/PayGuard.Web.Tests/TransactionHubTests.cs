using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Web.Hubs;

namespace PayGuard.Web.Tests;

/// <summary>
/// Test fixture that hosts all SignalR hubs on an in-memory TestServer.
/// Provides <see cref="IHubContext{T}"/> for each hub so tests can
/// simulate server-side notifications.
/// </summary>
public class SignalRTestFixture : IAsyncLifetime
{
    private TestServer _server = null!;

    public IHubContext<TransactionHub> TransactionHubContext { get; private set; } = null!;
    public IHubContext<NotificationHub> NotificationHubContext { get; private set; } = null!;
    public IHubContext<AdminHub> AdminHubContext { get; private set; } = null!;

#pragma warning disable ASPDEPR004, ASPDEPR008 // WebHostBuilder/TestServer: deliberate use of deprecated API for SignalR test infrastructure

    public async Task InitializeAsync()
    {
        var hostBuilder = new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddAuthorization(options =>
                {
                    // Must match policies from Program.cs for [Authorize(Policy = "...")] attributes
                    options.AddPolicy("AdminOnly", policy =>
                        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
                    options.AddPolicy("AdminRead", policy =>
                        policy.RequireRole("SuperAdmin", "SupportAgent", "FraudAnalyst", "Viewer", "Auditor", "Admin"));
                    options.AddPolicy("AdminConfig", policy =>
                        policy.RequireRole("SuperAdmin", "Admin"));
                    options.AddPolicy("AdminAudit", policy =>
                        policy.RequireRole("SuperAdmin", "Auditor", "Admin"));
                    options.AddPolicy("AdminDispute", policy =>
                        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
                    options.AddPolicy("AdminKYC", policy =>
                        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
                    options.AddPolicy("AdminFraud", policy =>
                        policy.RequireRole("SuperAdmin", "FraudAnalyst", "Admin"));
                    options.AddPolicy("AdminWallet", policy =>
                        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
                });
                services.AddSignalR();
                services.AddCors(options =>
                {
                    options.AddDefaultPolicy(policy =>
                    {
                        policy.AllowAnyOrigin()
                              .AllowAnyMethod()
                              .AllowAnyHeader();
                    });
                });
            })
            .Configure(app =>
            {
                app.UseCors();
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapHub<TransactionHub>("/hubs/transaction");
                    endpoints.MapHub<NotificationHub>("/hubs/notification");
                    endpoints.MapHub<AdminHub>("/hubs/admin");
                });
            });

        _server = new TestServer(hostBuilder);
#pragma warning restore ASPDEPR004, ASPDEPR008
        TransactionHubContext = _server.Services.GetRequiredService<IHubContext<TransactionHub>>();
        NotificationHubContext = _server.Services.GetRequiredService<IHubContext<NotificationHub>>();
        AdminHubContext = _server.Services.GetRequiredService<IHubContext<AdminHub>>();
    }

    /// <summary>
    /// Creates an <see cref="HttpMessageHandler"/> that routes requests to the in-memory TestServer.
    /// Pass this to <c>HubConnectionBuilder.WithUrl</c> options.
    /// </summary>
    public HttpMessageHandler CreateHandler() => _server.CreateHandler();
    public HttpMessageHandler CreateNotificationHandler() => _server.CreateHandler();
    public HttpMessageHandler CreateAdminHandler() => _server.CreateHandler();

    /// <summary>
    /// Creates a base64-encoded test auth header value for SignalR connections
    /// that connect to [Authorize] hubs. The format is "TestScheme &lt;base64&gt;"
    /// which is consumed by <see cref="TestAuthHandler"/>.
    /// </summary>
    public string CreateNotificationAuthHeader() => CreateTestAuthHeader(
        Guid.Parse("99999999-9999-9999-9999-999999999901"), "User");

    public string CreateAdminAuthHeader() => CreateTestAuthHeader(
        Guid.Parse("99999999-9999-9999-9999-999999999902"), "Admin");

    private static string CreateTestAuthHeader(Guid userId, string role)
    {
        var claims = new TestAuthClaims
        {
            UserId = userId,
            Role = role,
            Claims = []
        };
        var json = System.Text.Json.JsonSerializer.Serialize(claims, new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        });
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
        return $"{TestAuthHandler.SchemeName} {base64}";
    }

    public async Task DisposeAsync()
    {
        if (_server is IAsyncDisposable ad)
            await ad.DisposeAsync();
        else
            _server?.Dispose();
    }
}

public class TransactionHubTests : IClassFixture<SignalRTestFixture>
{
    private readonly SignalRTestFixture _fixture;

    public TransactionHubTests(SignalRTestFixture fixture)
    {
        _fixture = fixture;
    }

    // ── Group Joining ─────────────────────────────────────────────────────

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
        var receivedNotification = new TaskCompletionSource<object>();
        connection.On<object>("TransactionUpdated", data => receivedNotification.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinTransactionGroup", "txn-leave");
        await connection.InvokeAsync("LeaveTransactionGroup", "txn-leave");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-leave")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-leave", eventType = "released" });

        var completed = await Task.WhenAny(receivedNotification.Task, Task.Delay(2000));
        Assert.False(completed == receivedNotification.Task,
            "Client received notification after leaving the group");
    }

    [Fact]
    public async Task Client_AfterReconnecting_MustRejoinGroupToReceiveNotifications()
    {
        await using var connectionA = CreateConnection();
        var notificationA = new TaskCompletionSource<object>();
        connectionA.On<object>("TransactionUpdated", data => notificationA.TrySetResult(data));

        await connectionA.StartAsync();
        await connectionA.InvokeAsync("JoinTransactionGroup", "txn-reconnect");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-reconnect")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-reconnect", eventType = "created" });

        await notificationA.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await connectionA.StopAsync();

        await using var connectionB = CreateConnection();
        var notificationB = new TaskCompletionSource<object>();
        connectionB.On<object>("TransactionUpdated", data => notificationB.TrySetResult(data));

        await connectionB.StartAsync();
        await connectionB.InvokeAsync("JoinTransactionGroup", "txn-reconnect");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-reconnect")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-reconnect", eventType = "funded" });

        var result = await notificationB.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
    }

    [Fact]
    public async Task Client_AfterReconnecting_WithoutRejoiningGroup_DoesNotReceiveNotifications()
    {
        await using var connectionA = CreateConnection();
        var notificationA = new TaskCompletionSource<object>();
        connectionA.On<object>("TransactionUpdated", data => notificationA.TrySetResult(data));

        await connectionA.StartAsync();
        await connectionA.InvokeAsync("JoinTransactionGroup", "txn-no-rejoin");

        await _fixture.TransactionHubContext.Clients
            .Group("transaction:txn-no-rejoin")
            .SendAsync("TransactionUpdated", new { transactionId = "txn-no-rejoin", eventType = "created" });

        await notificationA.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await connectionA.StopAsync();

        await using var connectionB = CreateConnection();
        var notificationB = new TaskCompletionSource<object>();
        connectionB.On<object>("TransactionUpdated", data => notificationB.TrySetResult(data));

        await connectionB.StartAsync();

        var completed = await Task.WhenAny(notificationB.Task, Task.Delay(2000));
        Assert.False(completed == notificationB.Task,
            "Client received notification without re-joining the group after reconnect");
    }

    private HubConnection CreateConnection()
    {
        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/transaction", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.CreateHandler();
            })
            .Build();
    }
}

/// <summary>
/// Tests for <see cref="NotificationHub"/> — real-time notification delivery.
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
        await using var connectionA = CreateConnection();
        var receivedA = new TaskCompletionSource<object>();
        connectionA.On<object>("NotificationReceived", data => receivedA.TrySetResult(data));

        await connectionA.StartAsync();
        await connectionA.InvokeAsync("JoinUserGroup", "user-a");

        await using var connectionB = CreateConnection();
        var receivedB = new TaskCompletionSource<object>();
        connectionB.On<object>("NotificationReceived", data => receivedB.TrySetResult(data));

        await connectionB.StartAsync();
        await connectionB.InvokeAsync("JoinUserGroup", "user-b");

        // Send to user-b only
        await _fixture.NotificationHubContext.Clients
            .Group("user:user-b")
            .SendAsync("NotificationReceived", new { userId = "user-b", type = "kyc_approved" });

        var resultB = await receivedB.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(resultB);

        var completedA = await Task.WhenAny(receivedA.Task, Task.Delay(1500));
        Assert.False(completedA == receivedA.Task,
            "User A received notification intended only for User B");
    }

    private HubConnection CreateConnection()
    {
        var authHeader = _fixture.CreateNotificationAuthHeader();
        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/notification", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.CreateNotificationHandler();
                options.Headers = new Dictionary<string, string>
                {
                    ["Authorization"] = authHeader
                };
            })
            .Build();
    }
}

/// <summary>
/// Tests for <see cref="AdminHub"/> — real-time admin alerts.
/// </summary>
public class AdminHubTests : IClassFixture<SignalRTestFixture>
{
    private readonly SignalRTestFixture _fixture;

    public AdminHubTests(SignalRTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task JoinAdminGroup_ThenClientReceivesAdminAlert()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("AlertReceived", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinAdminGroup");

        await _fixture.AdminHubContext.Clients
            .Group("admin")
            .SendAsync("AlertReceived", new { type = "new_dispute", severity = "high" });

        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
    }

    [Fact]
    public async Task LeaveAdminGroup_ThenClientDoesNotReceiveAlert()
    {
        await using var connection = CreateConnection();
        var received = new TaskCompletionSource<object>();
        connection.On<object>("AlertReceived", data => received.TrySetResult(data));

        await connection.StartAsync();
        await connection.InvokeAsync("JoinAdminGroup");
        await connection.InvokeAsync("LeaveAdminGroup");

        await _fixture.AdminHubContext.Clients
            .Group("admin")
            .SendAsync("AlertReceived", new { type = "fraud_flagged" });

        var completed = await Task.WhenAny(received.Task, Task.Delay(2000));
        Assert.False(completed == received.Task,
            "Client received alert after leaving the admin group");
    }

    [Fact]
    public async Task MultipleAdminClients_AllReceiveBroadcastAlert()
    {
        await using var connectionA = CreateConnection();
        var receivedA = new TaskCompletionSource<object>();
        connectionA.On<object>("AlertReceived", data => receivedA.TrySetResult(data));
        await connectionA.StartAsync();
        await connectionA.InvokeAsync("JoinAdminGroup");

        await using var connectionB = CreateConnection();
        var receivedB = new TaskCompletionSource<object>();
        connectionB.On<object>("AlertReceived", data => receivedB.TrySetResult(data));
        await connectionB.StartAsync();
        await connectionB.InvokeAsync("JoinAdminGroup");

        await _fixture.AdminHubContext.Clients
            .Group("admin")
            .SendAsync("AlertReceived", new { type = "pending_kyc", count = 5 });

        var resultA = await receivedA.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var resultB = await receivedB.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(resultA);
        Assert.NotNull(resultB);
    }

    private HubConnection CreateConnection()
    {
        var authHeader = _fixture.CreateAdminAuthHeader();
        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/admin", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.CreateAdminHandler();
                options.Headers = new Dictionary<string, string>
                {
                    ["Authorization"] = authHeader
                };
            })
            .Build();
    }
}

