using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PayGuard.Shared.Abstractions;

namespace PayGuard.AdminApi.Hubs;

[Authorize(Policy = "AdminOnly")]
public class AdminHub : Hub
{
    private readonly UserConnectionTracker _connectionTracker;

    public AdminHub(UserConnectionTracker connectionTracker)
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

    public async Task JoinAdminGroup()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "admin");
    }

    public async Task LeaveAdminGroup()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "admin");
    }

    public async Task SubscribeToAuditStream()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "audit-stream");
    }

    public async Task UnsubscribeFromAuditStream()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "audit-stream");
    }

    private Guid? GetUserId()
    {
        var subClaim = Context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (Guid.TryParse(subClaim, out var userId))
            return userId;
        return null;
    }
}
