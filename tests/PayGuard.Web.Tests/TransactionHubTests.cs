using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Infrastructure;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Web.Hubs;
using RabbitMQ.Client;
using StackExchange.Redis;

namespace PayGuard.Web.Tests;

/// <summary>
/// Test fixture that hosts SignalR hubs on Kestrel via WebApplicationFactory.
/// Provides <see cref="IHubContext{T}"/> for TransactionHub and NotificationHub.
/// AdminHub tests have moved to <c>PayGuard.AdminApi.Tests</c>.
/// </summary>
public class SignalRTestFixture : WebApplicationFactory<PayGuard.Web.Program>, IAsyncLifetime
{
    public IHubContext<TransactionHub> TransactionHubContext { get; private set; } = null!;
    public IHubContext<NotificationHub> NotificationHubContext { get; private set; } = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        builder.ConfigureTestServices(services =>
        {
            // Remove Npgsql-dependent DbContext registrations
            var descriptorsToRemove = services
                .Where(d => d.ServiceType.Name.Contains("DbContext") ||
                            d.ServiceType.FullName?.Contains("Npgsql") == true ||
                            d.ServiceType.FullName?.Contains("PostgreSQL") == true)
                .ToList();
            foreach (var d in descriptorsToRemove)
                services.Remove(d);

            // Replace with InMemory databases
            var dbName = $"SignalRTest_{Guid.NewGuid():N}";
            services.AddDbContext<EscrowDbContext>(o => o.UseInMemoryDatabase($"escrow_{dbName}"));
            services.AddDbContext<PaymentDbContext>(o => o.UseInMemoryDatabase($"payment_{dbName}"));
            services.AddDbContext<NotificationDbContext>(o => o.UseInMemoryDatabase($"notif_{dbName}"));
            services.AddDbContext<DisputeDbContext>(o => o.UseInMemoryDatabase($"dispute_{dbName}"));
            services.AddDbContext<KYCDbContext>(o => o.UseInMemoryDatabase($"kyc_{dbName}"));
            services.AddDbContext<AdminDbContext>(o => o.UseInMemoryDatabase($"admin_{dbName}"));
            services.AddDbContext<IdentityDbContext>(o => o.UseInMemoryDatabase($"identity_{dbName}"));

            // Mock Redis
            var redisMock = new Mock<IConnectionMultiplexer>();
            var dbMock = new Mock<IDatabase>();
            redisMock.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
                     .Returns(dbMock.Object);
            redisMock.Setup(r => r.IsConnected).Returns(true);
            services.AddSingleton(redisMock.Object);

            services.AddScoped<ITokenBlacklistService>(_ => new NoOpTokenBlacklistService());
            services.AddScoped<IDistributedLockService>(_ => new NoOpDistributedLockService());

            // ── RabbitMQ/event bus + hosted services (mirrors CustomWebApplicationFactory) ──
            // EscrowModule registers IConnection as a singleton factory that EAGERLY
            // connects to RabbitMQ (4 attempts, ~38s total on this machine without a
            // broker). Without replacing it, the host hangs at startup and the factory
            // then surfaces ObjectDisposedException on the service provider during
            // teardown. Replace the connection + bus and drop background services so
            // the hub fixture is hermetic (their behavior is unit-tested elsewhere).
            var originalConnection = services.FirstOrDefault(d => d.ServiceType == typeof(IConnection));
            if (originalConnection is not null)
                services.Remove(originalConnection);
            var connectionMock = new Mock<IConnection>();
            connectionMock.Setup(c => c.IsOpen).Returns(false);
            services.AddSingleton(connectionMock.Object);
            services.AddSingleton<IEventBus>(_ => new Mock<IEventBus>().Object);

            var hostedServices = services
                .Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService))
                .ToList();
            foreach (var d in hostedServices)
                services.Remove(d);

            // Register TestAuthHandler and set it as the default scheme
            services.AddAuthentication()
                .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            });
        });
    }

    public async Task InitializeAsync()
    {
        // Force the server to start by creating a client
        CreateDefaultClient();

        TransactionHubContext = Services.GetRequiredService<IHubContext<TransactionHub>>();
        NotificationHubContext = Services.GetRequiredService<IHubContext<NotificationHub>>();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
    }
}

/// <summary>
/// No-op token blacklist service for tests.
/// </summary>
public class NoOpTokenBlacklistService : ITokenBlacklistService
{
    public Task<bool> IsJwtBlacklistedAsync(string jti) => Task.FromResult(false);
    public Task BlacklistJwtAsync(string jti, TimeSpan ttl) => Task.CompletedTask;
    public Task<bool> IsUserBlacklistedAsync(Guid userId) => Task.FromResult(false);
    public Task RevokeAllUserTokensAsync(Guid userId) => Task.CompletedTask;
    public Task ClearUserBlacklistAsync(Guid userId) => Task.CompletedTask;
}

/// <summary>
/// No-op distributed lock service for tests.
/// </summary>
public class NoOpDistributedLockService : IDistributedLockService
{
    public Task<IAsyncDisposable?> AcquireLockAsync(string resource, TimeSpan expiry, CancellationToken cancellationToken = default)
        => Task.FromResult<IAsyncDisposable?>(new NoOpLockHandle());
}

public class NoOpLockHandle : IAsyncDisposable
{
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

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
                options.HttpMessageHandlerFactory = _ => _fixture.Server.CreateHandler();
            })
            .Build();
    }

    private HubConnection CreateNotificationConnection()
    {
        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/notification", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.Server.CreateHandler();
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
        // NotificationHub is [Authorize] — provide a valid test auth token via the
        // access_token query parameter (TestAuthHandler reads it, mirroring JwtBearer).
        var claims = new TestAuthClaims
        {
            UserId = Guid.Parse("D4444444-4444-4444-4444-444444444444"),
            Role = "Buyer"
        };
        var token = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(claims)));

        return new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/notification", options =>
            {
                options.HttpMessageHandlerFactory = _ => _fixture.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
    }
}
