using Microsoft.AspNetCore.SignalR;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Web.Hubs;

public class TransactionHub : Hub
{
    private readonly UserConnectionTracker _connectionTracker;

    public TransactionHub(UserConnectionTracker connectionTracker)
    {
        _connectionTracker = connectionTracker;
    }

    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId();
        if (userId.HasValue)
            _connectionTracker.AddConnection(userId.Value, Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = GetUserId();
        if (userId.HasValue)
            _connectionTracker.RemoveConnection(userId.Value, Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinTransactionGroup(string transactionId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"transaction:{transactionId}");
    }

    public async Task LeaveTransactionGroup(string transactionId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"transaction:{transactionId}");
    }

    public async Task JoinUserGroup(string userId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
    }

    private Guid? GetUserId()
    {
        var subClaim = Context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (Guid.TryParse(subClaim, out var userId))
            return userId;
        return null;
    }
}
