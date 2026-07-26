using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace PayGuard.SignalR.Tests;

/// <summary>
/// Tests for AdminHub — real-time admin alerts via SignalR.
/// AdminHub is hosted by PayGuard.AdminApi (port 5002).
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

    [Fact]
    public async Task AdminGroup_Isolation_NonMemberDoesNotReceiveAlert()
    {
        // Two admin clients: one joins the group, one doesn't
        await using var memberConn = CreateConnection();
        var memberReceived = new TaskCompletionSource<object>();
        memberConn.On<object>("AlertReceived", data => memberReceived.TrySetResult(data));

        await using var nonMemberConn = CreateConnection();
        var nonMemberReceived = false;
        nonMemberConn.On<object>("AlertReceived", _ => nonMemberReceived = true);

        await memberConn.StartAsync();
        await nonMemberConn.StartAsync();
        await memberConn.InvokeAsync("JoinAdminGroup");
        // nonMemberConn does NOT join the group

        await _fixture.AdminHubContext.Clients
            .Group("admin")
            .SendAsync("AlertReceived", new { type = "test_alert" });

        var result = await memberReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
        await Task.Delay(500);
        Assert.False(nonMemberReceived, "Non-member client received admin alert");
    }

    private HubConnection CreateConnection(bool isAdmin = true)
    {
        var authHeader = isAdmin ? _fixture.CreateAdminAuthHeader() : _fixture.CreateUserAuthHeader();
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
